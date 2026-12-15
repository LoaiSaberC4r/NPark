using NPark.Application.Feature.Finance;
using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NPark.Application.Feature.TicketsManagement.Command.CollectEnterTickets;
using NPark.Application.Shared.Dto;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using NPark.Domain.Resource;

namespace NPark.Application.Feature.TicketsManagement.Query.GetUncollectedEnterTickets
{
    internal sealed class GetUncollectedEnterTicketsQueryHandler(
        IGenericRepository<Ticket> ticketRepository,
        IGenericRepository<TicketArchive> ticketArchiveRepository,
        IUnitOfWork db, FinanceAccess access, FinancialSources sources,
        ILogger<GetUncollectedEnterTicketsQueryHandler> logger)
        : IQueryHandler<GetUncollectedEnterTicketsQuery, GetUncollectedEnterTicketsResponse>
    {
        private const string TicketSource = "Ticket";
        private const string TicketArchiveSource = "TicketArchive";

        public async Task<Result<GetUncollectedEnterTicketsResponse>> Handle(
            GetUncollectedEnterTicketsQuery request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                var actor = await access.ReadAsync(cancellationToken, settlement: true);
                if (actor?.GateId is not Guid gateId)
                    return Result<GetUncollectedEnterTicketsResponse>.Fail(FinanceAccess.Denied);

                // Keep the legacy shape, but use the same eligibility and detail exclusions as collection.
                await using var read = await db.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, cancellationToken);
                var available = await sources.Query(membership: false, sanctionIds: [], paymentGate: gateId)
                    .Where(x => !x.Settled && !x.Ambiguous && (x.PricingMode == null || x.PricingMode == PriceType.Enter))
                    .Select(x => x.SourceRecordId).ToListAsync(cancellationToken);
                var ids = available.ToHashSet();
                var pending = await db.ListWithSpecAsync(new NPark.Application.Services.Matching<PendingEntryRequest>(
                    x => x.GateId == gateId && x.Status != EntryRequestStatus.Issued &&
                        x.PaymentConfirmedAtUtc != null && x.BaseAmount > 0 && x.SettledBy == null), cancellationToken);
                var liveTickets = await ticketRepository.ListWithSpecAsync(
                    new UncollectedEnterTicketsByGateSpec(gateId), cancellationToken);
                var archivedTickets = await ticketArchiveRepository.ListWithSpecAsync(
                    new UncollectedArchivedEnterTicketsByGateSpec(gateId), cancellationToken);
                await read.CommitAsync(cancellationToken);

                var liveTicketDetails = (liveTickets ?? Enumerable.Empty<Ticket>())
                    .Select(t => new UncollectedEnterTicketDetails
                    {
                        TicketId = t.Id,
                        TicketUniqueCode = t.UniqueCode,
                        Source = TicketSource,
                        StartDate = t.StartDate,
                        EndDate = t.EndDate,
                        OriginalPrice = t.Price,
                        VehicleNumber = t.VehicleNumber,
                        CardNumber = t.CardNumber,
                        IsSubscriber = t.IsSubscriber,
                        GateId = t.GateId,
                        ExitGateId = t.ExitGateId
                    });

                var archivedTicketDetails = (archivedTickets ?? Enumerable.Empty<TicketArchive>())
                    .Select(t => new UncollectedEnterTicketDetails
                    {
                        TicketId = t.Id,
                        TicketUniqueCode = t.UniqueCode,
                        Source = TicketArchiveSource,
                        StartDate = t.StartDate,
                        EndDate = t.EndDate,
                        OriginalPrice = t.Price,
                        VehicleNumber = t.VehicleNumber,
                        CardNumber = t.CardNumber,
                        IsSubscriber = t.IsSubscriber,
                        GateId = t.GateId,
                        ExitGateId = t.ExitGateId == Guid.Empty ? null : t.ExitGateId
                    });

                var tickets = liveTicketDetails.Concat(archivedTicketDetails)
                    .Where(t => ids.Contains(t.TicketId)).OrderByDescending(t => t.StartDate).ToList();

                var response = new GetUncollectedEnterTicketsResponse
                {
                    GateId = gateId,
                    TotalTicketsCount = tickets.Count,
                    TotalOriginalPrice = tickets.Sum(t => t.OriginalPrice),
                    Tickets = tickets,
                    PendingEntryPayments = pending.Where(x => ids.Contains(x.TicketId)).Select(EntryPaymentSummary.From).ToArray()
                };

                return Result<GetUncollectedEnterTicketsResponse>.Ok(response);
            }
            catch (OperationCanceledException)
            {
                logger.LogWarning("GetUncollectedEnterTickets operation was canceled.");
                throw;
            }
            catch (Exception ex)
            {
                logger.LogError(
                    ex,
                    "Unexpected error while getting uncollected enter tickets.");

                return Result<GetUncollectedEnterTicketsResponse>.Fail(
                    new Error(
                        Code: "Tickets.GetUncollectedEnterTickets.Unexpected",
                        Message: ErrorMessage.Tickets_GetUncollectedEnterTicketsUnexpected,
                        Type: ErrorType.Infrastructure));
            }
        }
    }
}
