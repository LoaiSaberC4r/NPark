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

public abstract record DrawerBreakdown(List<GateEmployeeBalance> Employees)
{
    public decimal BaseAmount => Employees.Sum(e => e.BaseAmount);
    public decimal SanctionAmount => Employees.Sum(e => e.SanctionAmount);
    public decimal MembershipAmount => Employees.Sum(e => e.MembershipAmount);
    public decimal NewMembershipAmount => Employees.Sum(e => e.NewMembershipAmount);
    public decimal RenewalAmount => Employees.Sum(e => e.RenewalAmount);
    public int BaseCount => Employees.Sum(e => e.BaseCount);
    public int SanctionCount => Employees.Sum(e => e.SanctionCount);
    public int MembershipCount => Employees.Sum(e => e.MembershipCount);
    public int NewMembershipCount => Employees.Sum(e => e.NewMembershipCount);
    public int RenewalCount => Employees.Sum(e => e.RenewalCount);
    public int SettlementEligibleCount => Employees.Sum(e => e.SettlementEligibleCount);
    public int ReviewCount => Employees.Sum(e => e.ReviewCount);
}

public record DrawerBalance(List<GateEmployeeBalance> Employees) : DrawerBreakdown(Employees)
{
    public decimal TotalOutstandingAmount => Employees.Sum(e => e.OutstandingAmount);
    public int TotalPaymentCount => Employees.Sum(e => e.PaymentCount);
    public decimal SettlementEligibleAmount => Employees.Sum(e => e.SettlementEligibleAmount);
    public decimal ReviewAmount => Employees.Sum(e => e.ReviewAmount);
}

public sealed record GateOutstandingBalance(Guid GateId, string Currency, List<GateEmployeeBalance> Employees,
    GatePaymentPage Transactions) : DrawerBalance(Employees);

public sealed record GateEmployeeBalance(Guid? EmployeeUserId, string? EmployeeName, int PaymentCount,
    decimal OutstandingAmount, decimal SettlementEligibleAmount, int SettlementEligibleCount, decimal BaseAmount,
    int BaseCount, decimal SanctionAmount, int SanctionCount, decimal MembershipAmount, int MembershipCount,
    decimal NewMembershipAmount, int NewMembershipCount, decimal RenewalAmount, int RenewalCount)
{
    public int ReviewCount => PaymentCount - SettlementEligibleCount;
    public decimal ReviewAmount => OutstandingAmount - SettlementEligibleAmount;

    internal static Task<List<GateEmployeeBalance>> ReadAsync(IQueryable<FinancialSource> payments, DbContext db,
        CancellationToken ct) =>
        (from p in payments
         join u in db.Set<User>().AsNoTracking() on p.EmployeeUserId equals u.Id into users
         from user in users.DefaultIfEmpty()
         group p by new { p.EmployeeUserId, Name = (string?)user.Name, Known = user != null } into g
         orderby g.Key.EmployeeUserId
         select new GateEmployeeBalance(g.Key.EmployeeUserId, g.Key.Name, g.Count(), g.Sum(x => x.Amount),
             g.Key.Known && g.Key.EmployeeUserId != Guid.Empty ? g.Sum(x => x.Ambiguous ? 0m : x.Amount) : 0m,
             g.Key.Known && g.Key.EmployeeUserId != Guid.Empty ? g.Count(x => !x.Ambiguous) : 0,
             g.Sum(x => x.Category == PaymentCategory.Base ? x.Amount : 0m),
             g.Count(x => x.Category == PaymentCategory.Base),
             g.Sum(x => x.Category == PaymentCategory.Sanction ? x.Amount : 0m),
             g.Count(x => x.Category == PaymentCategory.Sanction),
             g.Sum(x => x.Category == PaymentCategory.Membership ? x.Amount : 0m),
             g.Count(x => x.Category == PaymentCategory.Membership),
             g.Sum(x => x.Action == MembershipAction.Creation ? x.Amount : 0m),
             g.Count(x => x.Action == MembershipAction.Creation),
             g.Sum(x => x.Action == MembershipAction.Renewal ? x.Amount : 0m),
             g.Count(x => x.Action == MembershipAction.Renewal))).ToListAsync(ct);
}

public sealed record GatePaymentPage(int PageNumber, int PageSize, Guid? EmployeeUserId, int TotalItems,
    decimal FilteredOutstandingAmount, List<GatePayment> Data);

public sealed record GatePayment(Guid SourceRecordId, Guid? TicketId, Guid? EntryRequestId,
    string? TicketNumber, string? VehicleNumber, string? CardNumber, Guid? EmployeeUserId, string? EmployeeName,
    Guid PaymentGateId, DateTime? PaymentConfirmedAtUtc, DateOnly? BusinessDate, bool LegacyDate, decimal Amount,
    string? PricingMode, string Source, string? LifecycleStatus, bool Settled, bool Ambiguous, bool SettlementEligible, string Category,
    Guid? MembershipId, Guid? MembershipTransactionId, string? MembershipAction, string? MemberName);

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
        var payments = sources.Drawer(actor.Gate);
        var db = provider.Context;
        var employees = await GateEmployeeBalance.ReadAsync(payments, db, ct);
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
                join m in db.Set<MembershipTransaction>().AsNoTracking() on p.SourceRecordId equals m.Id into fees
                from fee in fees.DefaultIfEmpty()
                orderby p.ConfirmedUtc descending, p.Category, p.SourceRecordId
                select new
                {
                    Payment = p,
                    MemberName = p.Category == PaymentCategory.Membership ? fee.History.MemberName : null,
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
                    PaymentSource.Membership => null,
                    PaymentSource.PendingEntry => row.EntryState?.ToString(),
                    PaymentSource.Archive => "Archived",
                    PaymentSource.Sanction when row.Archived => "Archived",
                    PaymentSource.Sanction when !row.Active => null,
                    _ => row.Ended ? "Exited" : "Active"
                };
                var membership = row.Payment.Category == PaymentCategory.Membership;
                details.Add(new(p.SourceRecordId, membership ? null : p.ReferenceId, row.EntryId, row.Number,
                    membership ? null : row.Vehicle, membership ? null : row.Card,
                    p.EmployeeUserId, name, gateId, p.PaymentConfirmedAtUtc, p.BusinessDate, p.LegacyDate, p.Amount,
                    p.PricingMode, p.Source, state, p.Settled, ambiguous, !ambiguous, p.Category,
                    membership ? p.ReferenceId : null, membership ? p.SourceRecordId : null,
                    row.Payment.Action?.ToString(), row.MemberName));
            }
        }
        await read.CommitAsync(ct);
        return Result<GateOutstandingBalance>.Ok(new(gateId, "EGP", employees,
            new(filter.PageNumber, filter.PageSize, filter.EmployeeUserId, count, selected.Sum(x => x.OutstandingAmount), details)));
    }
}
