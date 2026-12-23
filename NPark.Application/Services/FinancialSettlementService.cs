using NPark.Application.Abstraction.Security;
using NPark.Application.Feature.Finance;
using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.EntityFrameworkCore;
using NPark.Application.Shared.Dto;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using NPark.Domain.Resource;

namespace NPark.Application.Services;

public enum SettlementKind { Enter, Exceed, Daily }

public sealed record SettleFinancialRecords(SettlementKind Kind) : ITransactionalCommand<SettlementBatch>;

public sealed record SettlementBatch(TicketCollectionTransaction Transaction, string CollectorName,
    IReadOnlyDictionary<Guid, string> CashierNames, IReadOnlyList<TicketExceedTransaction> Exceeds);

public interface IFinancialSettlementService
{
    Task<Result<SettlementBatch>> SettleAsync(SettlementKind kind, CancellationToken ct);
}

internal sealed class SettleFinancialRecordsHandler(IFinancialSettlementService service)
    : ICommandHandler<SettleFinancialRecords, SettlementBatch>
{
    public Task<Result<SettlementBatch>> Handle(SettleFinancialRecords request, CancellationToken ct) =>
        service.SettleAsync(request.Kind, ct);
}

internal sealed class FinancialSettlementService(IUnitOfWork db, FinanceAccess access, IParkingFinanceLock locks,
    ParkingBusinessClock clock, FinancialSources sources, ParkingSettlementWriter writer) : IFinancialSettlementService
{
    public async Task<Result<SettlementBatch>> SettleAsync(SettlementKind kind, CancellationToken ct)
    {
        var actor = await access.ReadAsync(ct, settlement: true);
        if (actor?.GateId is not Guid gateId)
            return Result<SettlementBatch>.Fail(FinanceAccess.Denied);
        if (access.WholeDrawerOnly(gateId))
            return Result<SettlementBatch>.Fail(DrawerErrors.Conflict("WholeDrawerRequired"));
        var collectorId = actor.Id;
        await locks.GateAsync(gateId, ct);
        var user = await db.Repository<User>().GetByIdAsync(collectorId, ct);
        var gate = await db.Repository<ParkingGate>().GetByIdAsync(gateId, ct);
        if (user is null || gate is null)
            return Reject("GateOrUser.NotFound", ErrorMessage.GateNotFound, ErrorType.NotFound);

        var paidAt = clock.LocalNow;
        var mode = gate.GateType == GateType.Entrance ? PriceType.Enter : PriceType.Exit;
        if (kind == SettlementKind.Enter && mode != PriceType.Enter)
            return Reject("Gate.InvalidForEnterCollection", ErrorMessage.GateInvalidForCollectExitPricing);
        var type = kind == SettlementKind.Exceed ? TicketCollectionTransactionType.ExceedTransactions :
            mode == PriceType.Enter ? TicketCollectionTransactionType.EnterTickets : TicketCollectionTransactionType.ExitTickets;
        var transaction = TicketCollectionTransaction.Create(type, gateId, collectorId, paidAt);
        var q = sources.Query(membership: false, paymentGate: gateId,
            baseIds: kind == SettlementKind.Exceed ? [] : null, sanctionIds: kind == SettlementKind.Exceed ? null : [])
            .Where(x => !x.Settled);
        if (kind == SettlementKind.Exceed)
            q = q.Where(x => x.Category == PaymentCategory.Sanction);
        else
        {
            q = q.Where(x => x.Category == PaymentCategory.Base && (x.PricingMode == mode || x.PricingMode == null));
            if (kind == SettlementKind.Daily)
            {
                var day = DateOnly.FromDateTime(paidAt);
                q = sources.ForDailyCollection(q, day);
            }
        }

        var rows = await q.ToListAsync(ct);
        if (rows.Count == 0)
            return Reject("Tickets.NoneToCollect", ErrorMessage.Tickets_NoneToCollect);
        if (rows.Any(x => x.Ambiguous))
            return Reject("Ticket.DuplicateHistory", "A payment needs reconciliation before collection.");
        var exceeds = await writer.ApplyAsync(transaction, rows, ct);
        if (transaction.TotalItemsCollected != rows.Count || transaction.TotalAmountCollected != rows.Sum(x => x.Amount))
            return Reject("Finance.SelectionChanged", "Review the selected payments.");

        transaction.BuildLinesFromTickets();
        var cashierIds = transaction.Lines.Select(x => x.ResponsibleUserId).OfType<Guid>().ToArray();
        var cashiers = await db.ListWithSpecAsync(new Matching<User>(x => cashierIds.Contains(x.Id)), ct);
        await db.Repository<TicketCollectionTransaction>().AddAsync(transaction, ct);
        return Result<SettlementBatch>.Ok(new(transaction, user.Name, cashiers.ToDictionary(x => x.Id, x => x.Name), exceeds));
    }

    private static Result<SettlementBatch> Reject(string code, string message, ErrorType type = ErrorType.Conflict) =>
        Result<SettlementBatch>.Fail(new Error(code, message, type));
}

public sealed class SettlementAudit(IAuditLogger audit, ILogger<SettlementAudit> logger)
{
    public async Task WriteAsync(SettlementBatch batch, SettlementKind kind)
    {
        var transaction = batch.Transaction;
        try
        {
            await audit.LogAsync(new AuditLogEntry(
                EventName: kind switch
                {
                    SettlementKind.Enter => "CollectEnterTicketsSucceeded",
                    SettlementKind.Exceed => "CollectTicketExceedTransactionsSucceeded",
                    _ => "CollectDailyTicketSucceeded"
                },
                EventCategory: "TicketManagement", StatusCode: StatusCodes.Status200OK,
                UserId: transaction.CollectedBy, GateId: transaction.GateId,
                Extra: new
                {
                    CollectionTransactionId = transaction.Id,
                    TransactionId = transaction.Id,
                    SettlementType = transaction.Type.ToString(),
                    LinesCount = transaction.Lines.Count,
                    TicketDetailsCount = transaction.Tickets.Count,
                    CollectedByUserId = transaction.CollectedBy,
                    transaction.GateId,
                    transaction.TotalItemsCollected,
                    transaction.TotalAmountCollected,
                    Cashiers = transaction.Lines.Select(line => line.ResponsibleUserId)
                }), CancellationToken.None);
        }
        catch (Exception e)
        {
            logger.LogWarning(e, "Post-commit audit write failed for collection {CollectionTransactionId}", transaction.Id);
        }
    }
}
