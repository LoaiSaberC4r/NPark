using System.Text.Json.Serialization;
using NPark.Application.Feature.Finance;
using NPark.Domain.Entities;
using NPark.Domain.Enums;

namespace NPark.Application.Feature.Dashboard;

[JsonDerivedType(typeof(TicketFilters))]
[JsonDerivedType(typeof(OperationFilters))]
[JsonDerivedType(typeof(MembershipFilters))]
[JsonDerivedType(typeof(MoneyFilters))]
[JsonDerivedType(typeof(RequestFilters))]
public record NavigationFilters(DateTime? FromUtc = null, DateTime? ToUtc = null);

public sealed record TicketFilters(string? View = null, DateTime? FromUtc = null, DateTime? ToUtc = null,
    DateTime? AsOfUtc = null, Guid? GateId = null, CustomerKind? CustomerType = null, Guid? MembershipId = null,
    DayOfWeek? Weekday = null, int? HourOfDay = null, int? MinimumDurationMinutes = null,
    int? MaximumDurationMinutes = null, bool? MissingIssuance = null, bool? InvalidDuration = null,
    bool? LegacyDuration = null, DateTime? EnteredBeforeUtc = null, GateRole? GateRole = null) : NavigationFilters(FromUtc, ToUtc);

public sealed record OperationFilters(string? View = null, DateTime? FromUtc = null, DateTime? ToUtc = null,
    Guid? GateId = null, Guid? TicketId = null, Guid? EntryRequestId = null, int? ControllerId = null,
    GateOperationCompletionMode? CompletionMode = null, OperationDate? DateBasis = null,
    string? Status = null, bool? ResourcesReserved = null) : NavigationFilters(FromUtc, ToUtc);

public sealed record MembershipFilters(string? View = null, Guid? MembershipId = null, Guid? PricingSchemeId = null,
    DateTime? FromUtc = null, DateTime? ToUtc = null) : NavigationFilters(FromUtc, ToUtc);

public sealed record RequestFilters(string View) : NavigationFilters;

public sealed record MoneyFilters(DateTime? FromUtc = null, DateTime? ToUtc = null, string? View = null,
    PaymentCategory? PaymentCategory = null, Guid? PaymentGateId = null, Guid? CashierId = null,
    Guid? SupervisorId = null, CustomerKind? CustomerType = null, SettlementState? SettlementStatus = null,
    bool? Ambiguous = null, bool? Unattributed = null, bool? Office = null, MembershipAction? Action = null,
    bool? ParkingOnly = null, bool? MissingCashier = null, bool? MissingPaymentGate = null, bool? MissingSupervisor = null,
    bool? Undated = null, Guid? SourceRecordId = null, Guid? SettlementId = null,
    Guid? MembershipId = null, Guid? TicketId = null, Guid? PricingSchemeId = null) : NavigationFilters(FromUtc, ToUtc);

public sealed record DrillDown(DashboardResource Resource, NavigationFilters Filters, Guid? Id = null)
{
    public string Scope => Filters is TicketFilters { AsOfUtc: not null } ? "AsOf" :
        Filters.FromUtc.HasValue ? "Period" :
        Filters is OperationFilters { View: "AwaitingPersistence" or "ReservedEntries" or "Pending" or "PendingExit" or "ExitAwaitingArchive" }
            or OperationFilters { ResourcesReserved: true } ? "Live" : Resource is DashboardResource.Payments or DashboardResource.Settlements
            or DashboardResource.EmployeeBalances or DashboardResource.Timeline or DashboardResource.GateOperations
            || Filters is MembershipFilters { View: "History" } ? "AllDates" : "Live";

    public string DateBasis => Scope is "Live" or "AsOf" && Resource is DashboardResource.GateOperations
        or DashboardResource.EntryRequests ? "State" : Basis(Resource, (Filters as TicketFilters)?.View ?? (Filters as MembershipFilters)?.View ?? (Filters as MoneyFilters)?.View, (Filters as OperationFilters)?.DateBasis);

    public static string Basis(DashboardResource resource, string? view, OperationDate? basis) => resource switch
    {
        DashboardResource.EmployeeBalances when view != "Period" => "State",
        DashboardResource.Payments or DashboardResource.EmployeeBalances => "ConfirmedAtUtc",
        DashboardResource.Settlements => "SettledAtUtc",
        DashboardResource.GateOperations => (basis ?? OperationDate.Created) + "AtUtc",
        DashboardResource.Tickets when view == "Issued" => "IssuedAtUtc",
        DashboardResource.Tickets when view == "CompletedExits" => "ExitConfirmedAtUtc",
        DashboardResource.Tickets when view == "ConfirmedEntries" => "EntryConfirmedAtUtc",
        DashboardResource.Memberships when view is "Creation" or "Renewal" or "History" => "PerformedAtUtc",
        DashboardResource.EntryRequests => "CreatedAtUtc",
        DashboardResource.Timeline => "OccurredAtUtc",
        DashboardResource.Gate or DashboardResource.Gates => "Mixed",
        _ => "State"
    };
}
