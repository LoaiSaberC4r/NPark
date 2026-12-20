using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using NPark.Application.Abstraction.Security;
using NPark.Application.Feature.Finance;
using NPark.Application.Services;
using NPark.Domain.Entities;
using NPark.Domain.Enums;

namespace NPark.Application.Feature.Dashboard;

public enum Section
{
    Overview, Traffic, Finance, MembershipSummary, Gates, TrafficTrends, Heatmap, Occupancy,
    FinanceTrends, MembershipAnalytics, Tickets, EntryRequests, Operations, Memberships, Alerts,
    Activity, Ticket, Timeline, EntryRequest, Operation, Gate, Membership, Payments, Settlements, Balances, Employee
}

public enum CustomerKind { Visitor, Subscriber, Unknown }
public enum Interval { Auto, Hourly, Daily, Weekly, Monthly }
public enum Movement { All, Entry, Exit }
public enum GateRole { Entry, Exit, Payment }
public enum SettlementState { Settled, Unsettled, Unresolved }
public enum OperationDate { Created, Outcome, Acknowledged, Completed, Published }
public enum Direction { Asc, Desc }

public sealed record DashboardFilter
{
    public DateOnly? From { get; init; }
    public DateOnly? To { get; init; }
    public DateTimeOffset? FromUtc { get; init; }
    public DateTimeOffset? ToUtc { get; init; }
    public DateTimeOffset? AsOfUtc { get; init; }
    public Interval? Granularity { get; init; }
    public Movement? MovementType { get; init; }
    public CustomerKind? CustomerType { get; init; }
    public string? View { get; init; }
    public DateTimeOffset? EnteredBeforeUtc { get; init; }
    public Guid? GateId { get; init; }
    public GateRole? GateRole { get; init; }
    public Guid? PaymentGateId { get; init; }
    public Guid? CashierId { get; init; }
    public Guid? SupervisorId { get; init; }
    public PaymentCategory? PaymentCategory { get; init; }
    public BasePaymentStatus? BasePaymentStatus { get; init; }
    public SettlementState? SettlementStatus { get; init; }
    public Guid? SettlementId { get; init; }
    public Guid? SourceRecordId { get; init; }
    public bool? MissingSupervisor { get; init; }
    public bool? MissingCashier { get; init; }
    public bool? MissingPaymentGate { get; init; }
    public bool? Ambiguous { get; init; }
    public bool? Undated { get; init; }
    public bool? InvalidDuration { get; init; }
    public bool? LegacyDuration { get; init; }
    public bool? MissingIssuance { get; init; }
    public bool? Unattributed { get; init; }
    public bool? Office { get; init; }
    public bool? ParkingOnly { get; init; }
    public MembershipAction? Action { get; init; }
    public Guid? PricingSchemeId { get; init; }
    public Guid? MembershipId { get; init; }
    public Guid? TicketId { get; init; }
    public Guid? EntryRequestId { get; init; }
    public Guid? UserId { get; init; }
    public string? Status { get; init; }
    public GateOperationType? OperationType { get; init; }
    public GateOperationCompletionMode? CompletionMode { get; init; }
    public int? ControllerId { get; init; }
    public string? ErrorCode { get; init; }
    public OperationDate? DateBasis { get; init; }
    public bool? PaymentConfirmed { get; init; }
    public bool? ResourcesReserved { get; init; }
    public DayOfWeek? Weekday { get; init; }
    public int? HourOfDay { get; init; }
    public int? MinimumDurationMinutes { get; init; }
    public int? MaximumDurationMinutes { get; init; }
    public string? Search { get; init; }
    public int PageNumber { get; init; } = 1;
    public int PageSize { get; init; } = 25;
    public string? SortBy { get; init; }
    public Direction? SortDirection { get; init; }
    public int Offset() => (PageNumber - 1) * PageSize;

    public static string Parameters(Section section)
    {
        const string dates = "From To FromUtc ToUtc ";
        const string page = "PageNumber PageSize SortBy SortDirection ";
        const string finance = dates + "PaymentGateId CashierId SupervisorId PaymentCategory CustomerType MissingCashier MissingPaymentGate MissingSupervisor ";
        return section switch
        {
            Section.Overview => "From To",
            Section.Gates or Section.Gate or Section.MembershipSummary => dates,
            Section.Traffic => dates + "GateId CustomerType",
            Section.TrafficTrends => dates + "GateId CustomerType Granularity",
            Section.Heatmap => dates + "GateId CustomerType MovementType",
            Section.MembershipAnalytics or Section.Occupancy => dates + "Granularity",
            Section.Balances => finance + page + "View SettlementStatus Office ParkingOnly Action PricingSchemeId Ambiguous Unattributed",
            Section.Finance => finance,
            Section.FinanceTrends => finance + "Granularity",
            Section.Payments or Section.Settlements => finance + page +
                "TicketId MembershipId SettlementStatus SettlementId SourceRecordId Unattributed Office ParkingOnly Action PricingSchemeId " +
                (section == Section.Payments ? "View Ambiguous Undated" : "View"),
            Section.Tickets => dates + page + "View AsOfUtc EnteredBeforeUtc GateId GateRole CustomerType CashierId BasePaymentStatus SettlementStatus Weekday HourOfDay MinimumDurationMinutes MaximumDurationMinutes Search MembershipId TicketId MissingIssuance InvalidDuration LegacyDuration",
            Section.EntryRequests => dates + page + "View Status GateId CashierId CustomerType PaymentConfirmed ResourcesReserved Search TicketId MembershipId",
            Section.Operations => dates + page + "View Status OperationType CompletionMode GateId ControllerId TicketId EntryRequestId UserId ErrorCode DateBasis ResourcesReserved",
            Section.Memberships => dates + page + "View PricingSchemeId Search MembershipId",
            Section.Activity or Section.Alerts => dates + page,
            Section.Timeline => page,
            _ => ""
        };
    }

    public bool Valid(Section section)
    {
        var names = Parameters(section).Split(' ');
        foreach (var property in typeof(DashboardFilter).GetProperties())
        {
            var value = property.GetValue(this);
            if (value is null || Equals(value, property.GetValue(Defaults))) continue;
            if (!names.Contains(property.Name) || value is Guid id && id == Guid.Empty ||
                value is Enum e && !Enum.IsDefined(e.GetType(), e)) return false;
        }
        return PageNumber > 0 && PageSize is > 0 and <= 100 && (long)PageNumber * PageSize <= int.MaxValue &&
            !(HourOfDay is < 0 or > 23 || MinimumDurationMinutes < 0 || MaximumDurationMinutes < 0 ||
              MinimumDurationMinutes >= MaximumDurationMinutes || ControllerId is < 1 or > 65535 ||
              Search?.Length > 128 || ErrorCode?.Length > 100 || FromUtc.HasValue != ToUtc.HasValue ||
              FromUtc.HasValue && (From.HasValue || To.HasValue) || FromUtc >= ToUtc ||
              PaymentGateId.HasValue && (Office == true || MissingPaymentGate == true) ||
              SupervisorId.HasValue && MissingSupervisor == true ||
              CashierId.HasValue && MissingCashier == true || Office == true && MissingPaymentGate == false ||
              MembershipId.HasValue && TicketId.HasValue ||
              section is Section.Payments or Section.Finance or Section.FinanceTrends or Section.Settlements or Section.Balances &&
              (PaymentCategory == Finance.PaymentCategory.Membership || MembershipId.HasValue || Action.HasValue ||
               PricingSchemeId.HasValue || Office == true) &&
                  (ParkingOnly == true || TicketId.HasValue || CustomerType == CustomerKind.Visitor ||
                   PaymentCategory is Finance.PaymentCategory.Base or Finance.PaymentCategory.Sanction) ||
              section == Section.Balances && (View is not (null or "Current" or "Period") ||
                  (View == "Period") != (From != null || To != null || FromUtc != null) ||
                  View != "Period" && SettlementStatus is not (null or SettlementState.Unsettled)) ||
              section == Section.Payments && (View is not (null or "SanctionTickets") ||
                  View == "SanctionTickets" && PaymentCategory != Finance.PaymentCategory.Sanction) ||
              section == Section.Settlements && SettlementStatus is SettlementState.Unresolved or SettlementState.Unsettled ||
              SettlementStatus == SettlementState.Unsettled && SettlementId.HasValue);
    }
    private static readonly DashboardFilter Defaults = new();
}

public sealed record DashboardOptions
{
    public int LongStayMinutes { get; init; } = 1440;
    public int RepeatedFailures { get; init; } = 3;
    public int CompletionDelaySeconds { get; init; } = 30;
    public int StaleMinutes { get; init; } = 60;
}

public sealed record DashboardRange(DateTime FromUtc, DateTime ToUtc);
public sealed record DashboardMetadata(DateTime GeneratedAtUtc, string BusinessTimeZone, string Scope, string DateBasis, string AccessScope, Guid? ScopeGateId,
    DashboardRange? Range, string DataStatus, IReadOnlyCollection<string> Warnings, int LegacyFallbackCount);
public sealed record Pagination(int PageNumber, int PageSize, int TotalItems)
{
    public int TotalPages => (int)Math.Ceiling((double)TotalItems / PageSize);
}
public enum DashboardResource
{
    Overview, ParkingConfiguration, Tickets, Ticket, Timeline, Gate, GateOperations, GateOperation, EntryRequests,
    EntryRequest, Memberships, Membership, Payments, Settlements, Employee, EmployeeBalances, Gates
}
public abstract record DashboardResponse(DashboardMetadata Metadata, DashboardFilter AppliedFilters,
    IReadOnlyDictionary<string, DrillDown> Navigation, Pagination? Pagination, decimal? TotalAmount,
    FinancialQuality? Quality)
{
    public FinancialTotals? Totals { get; init; }
}
public sealed record DashboardResponse<T>(DashboardMetadata Metadata, T Data, DashboardFilter AppliedFilters,
    IReadOnlyDictionary<string, DrillDown> Navigation, Pagination? Pagination, decimal? TotalAmount,
    FinancialQuality? Quality) : DashboardResponse(Metadata, AppliedFilters, Navigation, Pagination, TotalAmount, Quality);
public sealed record FinancialQuality(int UndatedCount, decimal UndatedAmount, int AmbiguousCount, decimal AmbiguousAmount);
public sealed record DashboardQuery(Section Section, DashboardFilter Filter, Guid? Id = null) : IQuery<DashboardResponse>
{
    public bool CanReadDetails { get; init; }
    public bool CanReadEmployees { get; init; }
}
public interface IDashboardReader
{
    Task<DashboardResponse?> ReadAsync(DashboardQuery request, CancellationToken ct, FinanceActor? finance = null);
}
public sealed class InvalidDashboardFilter(string message) : Exception(message);

internal sealed class DashboardQueryHandler(IDashboardReader reader, OperationalGateAccess access,
    IHttpContextAccessor http, IDbContextProvider provider, FinanceAccess financeAccess) : IQueryHandler<DashboardQuery, DashboardResponse>
{
    public async Task<Result<DashboardResponse>> Handle(DashboardQuery query, CancellationToken ct)
    {
        var actor = http.HttpContext?.User;
        FinanceActor? finance = null;
        if (query.Section is Section.Payments or Section.Settlements or Section.Balances)
        {
            finance = await financeAccess.ReadAsync(ct);
            var f = query.Filter;
            if (finance == null || !finance.Global && (
                f.PaymentGateId.HasValue && f.PaymentGateId != finance.GateId ||
                finance.GateId.HasValue && (f.MissingPaymentGate == true || f.Office == true) ||
                !finance.Parking && (f.PaymentCategory is PaymentCategory.Base or PaymentCategory.Sanction ||
                    f.ParkingOnly == true || f.TicketId.HasValue) ||
                !finance.Membership && (f.PaymentCategory == PaymentCategory.Membership || f.MembershipId.HasValue ||
                    f.Office == true || f.Action.HasValue || f.PricingSchemeId.HasValue)))
                return Result<DashboardResponse>.Fail(FinanceAccess.Denied);
        }
        // Navigation follows the same persisted and token grants as its targets.
        var details = false;
        var employees = false;
        if (finance is not { Global: false })
        {
            if (actor == null || finance == null && !await access.DashboardAsync(actor, ct))
                return Result<DashboardResponse>.Fail(OperationalGateAccess.Denied);
            var grants = await provider.Context.Set<Role>().AsNoTracking()
                .Where(r => r.Id == Domain.FileNames.SystemRoles.AdminRoleId)
                .SelectMany(r => r.GetPermissions.Select(p => p.Permission.NameEn)).ToListAsync(ct);
            bool Has(string grant) => grants.Contains(grant) && actor.GetPermissions().Contains(grant, StringComparer.OrdinalIgnoreCase);
            details = Has("GetTickets") && Has("ReadMembershipHistory");
            employees = details && Has("Read");
            if (!details && (finance == null || query.Section == Section.Settlements) ||
                !employees && query.Section == Section.Employee)
                return Result<DashboardResponse>.Fail(OperationalGateAccess.Denied);
        }
        query = query with { CanReadDetails = details, CanReadEmployees = employees };
        try
        {
            if (query.Id == Guid.Empty || !query.Filter.Valid(query.Section))
                throw new InvalidDashboardFilter("Check query fields, IDs, dates, page size and filter combinations.");
            var response = await reader.ReadAsync(query, ct, finance);
            return response == null
                ? Result<DashboardResponse>.Fail(Error.NotFound("Dashboard.NotFound", "Record not found."))
                : Result<DashboardResponse>.Ok(response);
        }
        catch (InvalidDashboardFilter error)
        {
            return Result<DashboardResponse>.Fail(Error.Validation("Dashboard.InvalidFilter", error.Message));
        }
    }
}
