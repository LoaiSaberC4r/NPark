using System.Data;
using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using Microsoft.EntityFrameworkCore;
using NPark.Application.Services;
using NPark.Domain.Entities;
using NPark.Domain.Enums;

namespace NPark.Application.Feature.Finance;

public sealed record GetGateOutstandingBalance : IQuery<GateOutstandingBalance>
{
    public Guid? GateId { get; init; }
    public Guid? EmployeeUserId { get; init; }
    public int PageNumber { get; init; } = 1;
    public int PageSize { get; init; } = 25;
}

public sealed record GateOutstandingBalance(Guid GateId, string Currency, decimal TotalOutstandingAmount,
    int TotalPaymentCount, decimal SettlementEligibleAmount, decimal ReviewAmount,
    List<GateEmployeeBalance> Employees, GatePaymentPage Transactions)
{
    public decimal BaseAmount => Employees.Sum(e => e.BaseAmount);
    public decimal SanctionAmount => Employees.Sum(e => e.SanctionAmount);
    public int BaseCount => Employees.Sum(e => e.BaseCount);
    public int SanctionCount => Employees.Sum(e => e.SanctionCount);
}

public sealed record GateEmployeeBalance(Guid? EmployeeUserId, string? EmployeeName, int PaymentCount,
    decimal OutstandingAmount, decimal SettlementEligibleAmount, decimal BaseAmount, int BaseCount)
{
    public int SanctionCount => PaymentCount - BaseCount;
    public decimal SanctionAmount => OutstandingAmount - BaseAmount;
    public decimal ReviewAmount => OutstandingAmount - SettlementEligibleAmount;
}

public sealed record GatePaymentPage(int PageNumber, int PageSize, Guid? EmployeeUserId, int TotalItems,
    decimal FilteredOutstandingAmount, List<GatePayment> Data);

public sealed record GatePayment(Guid SourceRecordId, Guid TicketId, Guid? EntryRequestId,
    string? TicketNumber, string? VehicleNumber, string? CardNumber, Guid? EmployeeUserId, string? EmployeeName,
    Guid PaymentGateId, DateTime? PaymentConfirmedAtUtc, DateOnly? BusinessDate, bool LegacyDate, decimal Amount,
    string? PricingMode, string Source, string? LifecycleStatus, bool Settled, bool Ambiguous, bool SettlementEligible, string Category);

internal sealed class GateOutstandingBalanceHandler(FinancialSources sources, OperationalGateAccess access, IUnitOfWork unit,
    IDbContextProvider provider, ParkingBusinessClock clock) : IQueryHandler<GetGateOutstandingBalance, GateOutstandingBalance>
{
    public async Task<Result<GateOutstandingBalance>> Handle(GetGateOutstandingBalance request, CancellationToken ct)
    {
        var filter = new FinanceFilter { GateId = request.GateId, EmployeeUserId = request.EmployeeUserId,
            PageNumber = request.PageNumber, PageSize = request.PageSize };
        if (!filter.Valid) return Result<GateOutstandingBalance>.Fail(FinanceFilter.Invalid);

        await using var read = await unit.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (await access.CurrentAsync(GatePurpose.Balance, ct, filter.GateId) is not { } actor)
            return Result<GateOutstandingBalance>.Fail(FinanceAccess.Denied);

        // Suppression and settlement evidence must be evaluated before any employee filter.
        var gateId = actor.Gate.Id;
        var entrance = actor.Gate.GateType == GateType.Entrance;
        var payments = sources.Query(membership: false, sanctionIds: entrance ? [] : null, paymentGate: gateId)
            .Where(p => !p.Settled);
        if (entrance) payments = payments.Where(p => p.PricingMode != PriceType.Exit);
        var db = provider.Context;
        var byEmployee = from p in payments
                         join u in db.Set<User>().AsNoTracking() on p.EmployeeUserId equals u.Id into users
                         from user in users.DefaultIfEmpty()
                         group p by new { p.EmployeeUserId, Name = (string?)user.Name, Known = user != null } into g
                         orderby g.Key.EmployeeUserId
                         select new GateEmployeeBalance(g.Key.EmployeeUserId, g.Key.Name, g.Count(),
                             g.Sum(x => x.Amount), g.Key.Known && g.Key.EmployeeUserId != Guid.Empty ? g.Sum(x => x.Ambiguous ? 0m : x.Amount) : 0m,
                             g.Sum(x => x.Category == PaymentCategory.Base ? x.Amount : 0m),
                             g.Count(x => x.Category == PaymentCategory.Base));
        var employees = await byEmployee.ToListAsync(ct);
        var selected = employees.Where(e => filter.EmployeeUserId == null || e.EmployeeUserId == filter.EmployeeUserId).ToList();
        var count = selected.Sum(e => e.PaymentCount);
        var details = new List<GatePayment>();
        if (filter.Offset < count)
        {
            if (filter.EmployeeUserId.HasValue) payments = payments.Where(p => p.EmployeeUserId == filter.EmployeeUserId);
            var page = payments.OrderByDescending(p => p.ConfirmedUtc).ThenBy(p => p.Category).ThenBy(p => p.SourceRecordId)
                .Skip(filter.Offset).Take(filter.PageSize);
            // Each join is bounded by a unique ticket ID. Select display fields from the winning source only.
            var rows = await (from p in page
                join e in db.Set<PendingEntryRequest>().AsNoTracking() on p.ReferenceId equals e.TicketId into pending
                from entry in pending.DefaultIfEmpty()
                join t in db.Set<Ticket>().AsNoTracking() on p.ReferenceId equals t.Id into live
                from ticket in live.DefaultIfEmpty()
                join a in db.Set<TicketArchive>().AsNoTracking() on p.ReferenceId equals a.Id into past
                from archive in past.DefaultIfEmpty()
                join s in db.Set<TicketExceedTransaction>().AsNoTracking() on p.SourceRecordId equals s.Id into sanctions
                from sanction in sanctions.DefaultIfEmpty()
                orderby p.ConfirmedUtc descending, p.Category, p.SourceRecordId
                select new
                {
                    Payment = p,
                    EntryId = p.Category == PaymentCategory.Base && entry.GateId == gateId && (actor.Supervisor || entry.UserId == actor.User) ? (Guid?)entry.Id : null,
                    EntryState = (EntryRequestStatus?)entry.Status,
                    Number = p.Source == PaymentSource.Sanction ? sanction.TicketUniqueCode : p.Source == PaymentSource.Archive ? archive.UniqueCode :
                        p.Source == PaymentSource.Ticket ? ticket.UniqueCode : null,
                    Vehicle = p.Source == PaymentSource.Sanction ? sanction.VehicleNumber : p.Source == PaymentSource.Archive ? archive.VehicleNumber :
                        p.Source == PaymentSource.Ticket ? ticket.VehicleNumber : entry.VehicleNumber,
                    Card = p.Source == PaymentSource.Sanction ? sanction.CardNumber : p.Source == PaymentSource.Archive ? archive.CardNumber :
                        p.Source == PaymentSource.Ticket ? ticket.CardNumber : entry.CardNumber,
                    Archived = archive != null, Active = ticket != null, Ended = ticket.EndDate != null
                }).ToListAsync(ct);
            var names = employees.Where(e => e.EmployeeUserId.HasValue)
                .ToDictionary(e => e.EmployeeUserId!.Value, e => e.EmployeeName);
            foreach (var row in rows)
            {
                var p = row.Payment.Line(clock);
                var name = p.EmployeeUserId is Guid id ? names.GetValueOrDefault(id) : null;
                var ambiguous = p.Ambiguous || name == null || p.EmployeeUserId == Guid.Empty;
                var state = row.Payment.Source switch
                {
                    PaymentSource.PendingEntry => row.EntryState?.ToString(),
                    PaymentSource.Archive => "Archived",
                    PaymentSource.Sanction when row.Archived => "Archived",
                    PaymentSource.Sanction when !row.Active => null,
                    _ => row.Ended ? "Exited" : "Active"
                };
                details.Add(new(p.SourceRecordId, p.ReferenceId, row.EntryId, row.Number, row.Vehicle, row.Card,
                    p.EmployeeUserId, name, gateId, p.PaymentConfirmedAtUtc, p.BusinessDate, p.LegacyDate, p.Amount,
                    p.PricingMode, p.Source, state, p.Settled, ambiguous, !ambiguous, p.Category));
            }
        }
        await read.CommitAsync(ct);
        return Result<GateOutstandingBalance>.Ok(new(gateId, "EGP", employees.Sum(x => x.OutstandingAmount),
            employees.Sum(x => x.PaymentCount), employees.Sum(x => x.SettlementEligibleAmount),
            employees.Sum(x => x.ReviewAmount), employees,
            new(filter.PageNumber, filter.PageSize, filter.EmployeeUserId, count, selected.Sum(x => x.OutstandingAmount), details)));
    }
}
