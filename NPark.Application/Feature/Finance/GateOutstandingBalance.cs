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
    List<GateEmployeeBalance> Employees, GatePaymentPage Transactions);

public sealed record GateEmployeeBalance(Guid? EmployeeUserId, string? EmployeeName, int PaymentCount,
    decimal OutstandingAmount, decimal SettlementEligibleAmount)
{
    public decimal ReviewAmount => OutstandingAmount - SettlementEligibleAmount;
}

public sealed record GatePaymentPage(int PageNumber, int PageSize, Guid? EmployeeUserId, int TotalItems,
    decimal FilteredOutstandingAmount, List<GatePayment> Data);

public sealed record GatePayment(Guid SourceRecordId, Guid TicketId, Guid? EntryRequestId,
    string? TicketNumber, string? VehicleNumber, string? CardNumber, Guid? EmployeeUserId, string? EmployeeName,
    Guid PaymentGateId, DateTime? PaymentConfirmedAtUtc, DateOnly? BusinessDate, bool LegacyDate, decimal Amount,
    string? PricingMode, string Source, string? LifecycleStatus, bool Settled, bool Ambiguous, bool SettlementEligible);

internal sealed class GateOutstandingBalanceHandler(FinancialSources sources, FinanceAccess access, IUnitOfWork unit,
    IDbContextProvider provider, ParkingBusinessClock clock) : IQueryHandler<GetGateOutstandingBalance, GateOutstandingBalance>
{
    public async Task<Result<GateOutstandingBalance>> Handle(GetGateOutstandingBalance request, CancellationToken ct)
    {
        var filter = new FinanceFilter { GateId = request.GateId, EmployeeUserId = request.EmployeeUserId,
            PageNumber = request.PageNumber, PageSize = request.PageSize };
        if (!filter.Valid) return Result<GateOutstandingBalance>.Fail(FinanceFilter.Invalid);

        await using var read = await unit.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (await access.EntranceBalanceAsync(filter.GateId, ct) is not { } actor)
            return Result<GateOutstandingBalance>.Fail(FinanceAccess.Denied);

        // Suppression and settlement evidence must be evaluated before any employee filter.
        var payments = sources.Query(membership: false, sanctionIds: [], paymentGate: actor.Gate)
            .Where(p => !p.Settled && p.PricingMode != PriceType.Exit);
        var db = provider.Context;
        var byEmployee = from p in payments
                         join u in db.Set<User>().AsNoTracking() on p.EmployeeUserId equals u.Id into users
                         from user in users.DefaultIfEmpty()
                         group p by new { p.EmployeeUserId, Name = (string?)user.Name, Known = user != null } into g
                         orderby g.Key.EmployeeUserId
                         select new GateEmployeeBalance(g.Key.EmployeeUserId, g.Key.Name, g.Count(),
                             g.Sum(x => x.Amount), g.Key.Known && g.Key.EmployeeUserId != Guid.Empty ? g.Sum(x => x.Ambiguous ? 0m : x.Amount) : 0m);
        var employees = await byEmployee.ToListAsync(ct);
        var selected = employees.Where(e => filter.EmployeeUserId == null || e.EmployeeUserId == filter.EmployeeUserId).ToList();
        var count = selected.Sum(e => e.PaymentCount);
        var details = new List<GatePayment>();
        if (filter.Offset < count)
        {
            if (filter.EmployeeUserId.HasValue) payments = payments.Where(p => p.EmployeeUserId == filter.EmployeeUserId);
            var page = payments.OrderByDescending(p => p.ConfirmedUtc).ThenBy(p => p.SourceRecordId)
                .Skip(filter.Offset).Take(filter.PageSize);
            // Each join is bounded by a unique ticket ID. Select display fields from the winning source only.
            var rows = await (from p in page
                join e in db.Set<PendingEntryRequest>().AsNoTracking() on p.SourceRecordId equals e.TicketId into pending
                from entry in pending.DefaultIfEmpty()
                join t in db.Set<Ticket>().AsNoTracking() on p.SourceRecordId equals t.Id into live
                from ticket in live.DefaultIfEmpty()
                join a in db.Set<TicketArchive>().AsNoTracking() on p.SourceRecordId equals a.Id into past
                from archive in past.DefaultIfEmpty()
                orderby p.ConfirmedUtc descending, p.SourceRecordId
                select new
                {
                    Payment = p,
                    EntryId = entry.GateId == actor.Gate && (actor.Supervisor || entry.UserId == actor.User) ? (Guid?)entry.Id : null,
                    EntryState = (EntryRequestStatus?)entry.Status,
                    Number = p.Source == PaymentSource.Archive ? archive.UniqueCode :
                        p.Source == PaymentSource.Ticket ? ticket.UniqueCode : null,
                    Vehicle = p.Source == PaymentSource.Archive ? archive.VehicleNumber :
                        p.Source == PaymentSource.Ticket ? ticket.VehicleNumber : entry.VehicleNumber,
                    Card = p.Source == PaymentSource.Archive ? archive.CardNumber :
                        p.Source == PaymentSource.Ticket ? ticket.CardNumber : entry.CardNumber,
                    Ended = ticket.EndDate != null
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
                    _ => row.Ended ? "Exited" : "Active"
                };
                details.Add(new(p.SourceRecordId, p.ReferenceId, row.EntryId, row.Number, row.Vehicle, row.Card,
                    p.EmployeeUserId, name, actor.Gate, p.PaymentConfirmedAtUtc, p.BusinessDate, p.LegacyDate, p.Amount,
                    p.PricingMode, p.Source, state, p.Settled, ambiguous, !ambiguous));
            }
        }
        await read.CommitAsync(ct);
        return Result<GateOutstandingBalance>.Ok(new(actor.Gate, "EGP", employees.Sum(x => x.OutstandingAmount),
            employees.Sum(x => x.PaymentCount), employees.Sum(x => x.SettlementEligibleAmount),
            employees.Sum(x => x.ReviewAmount), employees,
            new(filter.PageNumber, filter.PageSize, filter.EmployeeUserId, count, selected.Sum(x => x.OutstandingAmount), details)));
    }
}
