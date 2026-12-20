using NPark.Application.Feature.Finance;
using NPark.Application.Services;
using NPark.Domain.Entities;
using NPark.Domain.Enums;

namespace NPark.Application.Feature.Dashboard;

public sealed record OverviewData(Capacity Capacity, OccupancySplit Occupancy, LiveTickets Tickets, LiveOperations Operations);
public sealed record OccupancySplit(int Visitors, int Subscribers, int Unknown, int VehiclesInside);
public sealed record LiveTickets(int ActiveTickets, int OvernightVehicles, int ExpiredExitValidity, int LongStayVehicles,
    int LongStayMinutes, DurationSummary Duration, int UnconfirmedTickets);
public sealed record LiveOperations(int PendingEntries, int EntriesAwaitingHardware, int EntriesAwaitingCompletion,
    int PaidUnissuedEntries, int FailedEntries, int PendingExits, int ExitsAwaitingArchive, int AwaitingPersistence);
public sealed record DurationBand(int MinimumDurationMinutes, int? MaximumDurationMinutes, int Count, DrillDown DrillDown);
public sealed record DurationSummary(int SampleCount, int InvalidCount, int LegacyFallbackCount, double? AverageMinutes,
    double? MedianMinutes, double? P90Minutes, double? MaximumMinutes, DurationBand[] Distribution);

public sealed record Comparison(decimal Current, decimal Previous, decimal Change, decimal? ChangePercentage);
public sealed record TrafficComparison(DateTime FromUtc, DateTime ToUtc, Comparison IssuedTickets, Comparison ConfirmedEntries,
    Comparison CompletedExits, Comparison TotalMovements);
public sealed record CustomerTraffic(CustomerKind CustomerType, int Entries, int Exits, DrillDown EntryDrillDown, DrillDown ExitDrillDown);
public sealed record TrafficSummary(int IssuedTickets, int MissingIssuanceTimes, int ConfirmedEntries, int CompletedExits,
    int TotalMovements, List<CustomerTraffic> ByCustomer, DurationSummary Duration, TrafficComparison Comparison,
    int InsideBeforePeriod);
public sealed record TrafficSeries(Interval Granularity, TrafficPoint[] Points);
public sealed record TrafficPoint(DateTime FromUtc, DateTime ToUtc, int ConfirmedEntries, int CompletedExits,
    int TotalMovements, DrillDown EntryDrillDown, DrillDown ExitDrillDown);
public sealed record HeatmapData(IEnumerable<HeatCell> Hourly, IEnumerable<HeatCell> Weekdays, IEnumerable<HeatCell> Cells,
    HeatCell? PeakEntryHour = null, HeatCell? PeakExitHour = null, HeatCell? PeakTotalHour = null, PeakDay? PeakTrafficDay = null);
public sealed record HeatCell(DayOfWeek? Weekday, int? HourOfDay, int ObservationCount, int Entries, int Exits,
    int Total, double? Average, int? MaximumSpecificHour, DrillDown? EntryDrillDown, DrillDown? ExitDrillDown);
public sealed record PeakDay(DateOnly Date, int Total, DrillDown? Entries, DrillDown? Exits);
public sealed record OccupancyPoint(DateTime FromUtc, DateTime ToUtc, int Opening, int Closing, int Peak, double Average,
    DrillDown OpeningDrillDown, DrillDown ClosingDrillDown, DrillDown PeakDrillDown);
public sealed record OccupancyHistory(Interval Granularity, int? Opening, int? Closing, int? Peak, List<OccupancyPoint> Points,
    double? Average, int? HistoricalCapacity = null, decimal? PeakPercentage = null, double? MinutesFull = null,
    double? MinutesAboveWarning = null);

public sealed record HistoricalVehicle(Guid TicketId, string RecordType, Guid? EntryRequestId, string? VehicleNumber,
    CustomerKind CustomerType, Guid? MembershipId, Guid EntryGateId, DateTime? EntryConfirmedAtUtc, bool LegacyEntry,
    double? DurationMinutes, bool Inside, DrillDown DrillDown);
public sealed record RelatedOperation(Guid Id, GateOperationStatus Status, GateOperationType Type,
    GateOperationCompletionMode CompletionMode, string? ErrorCode, DateTime CreatedAtUtc);
public sealed record TicketDetail(TicketSession Ticket, bool HasCard, List<Money> Payments, List<RelatedOperation> Operations,
    List<Guid> AttachmentIds, List<Guid> CaptureIds);
public sealed record EntryRequestRow(Guid Id, Guid TicketId, string? VehicleNumber, Guid? MembershipId, Guid GateId,
    Guid UserId, int ControllerId, EntryRequestStatus Status, PriceType PricingMode, Guid? PricingSchemeId, decimal BaseAmount,
    DateTime? PaymentConfirmedAtUtc, Guid? SettledBy, Guid? SettlementId, bool ResourcesReserved,
    Guid? CurrentOperationId, DateTime CreatedAtUtc, DateTime? CompletedAtUtc, Guid? LprCaptureId);

public sealed record GateSummary(bool MqttAckSubscriptionReady, bool EnableExitGateMqtt, int AckTimeoutSeconds,
    int DispatchWaitTimeoutSeconds, int StaleMinutes, List<GateData> Gates, BusiestGate? BusiestGate);
public sealed record BusiestGate(Guid GateId, int GateNumber, int MovementCount, DrillDown Entries, DrillDown Exits);
public sealed record GateData(Guid GateId, int GateNumber, GateType GateType, int ParkingSystemConfigurationId,
    bool? HasScanner, bool IsAssigned, bool? IsOccupied, int? ControllerId, string ControllerStatus, DateTime? LastEvidenceUtc,
    DrillDown Operations, DrillDown? AckEvidence, DateTime? LastAckUtc, DateTime? LastSuccessfulAckUtc,
    CurrentOperation? CurrentOperation, int Reservations, bool ControllerReserved, DrillDown ReservedOperations,
    int ConfirmedEntries, int CompletedExits, DrillDown EntryDrillDown, DrillDown ExitDrillDown,
    IEnumerable<GateOutcome> Outcomes, HardwareSummary Hardware, LatencySummary Latency, IEnumerable<GateRevenue> Revenue,
    DrillDown DrillDown);
public sealed record CurrentOperation(Guid Id, GateOperationStatus Status, GateOperationType Type, DateTime CreatedAtUtc);
public sealed record GateOutcome(GateOperationStatus Status, int Count, DrillDown DrillDown);
public sealed record HardwareSummary(int Successes, int Denominator, decimal? SuccessRate, DrillDown DrillDown);
public sealed record LatencySummary(int Samples, double? AverageMs, int? MaximumMs, DrillDown DrillDown);
public sealed record GateRevenue(PaymentCategory PaymentCategory, decimal Amount, DrillDown DrillDown, int Count,
    PaymentCohort[] BySettlementState, EmployeePerformance[] Supervisors);
public sealed record OperationRow(Guid Id, string CommandId, GateOperationType OperationType, GateOperationCompletionMode CompletionMode,
    GateOperationStatus Status, Guid GateId, int ControllerId, Guid? TicketId, Guid? EntryRequestId, Guid? UserId,
    string? ErrorCode, byte? AckStatusCode, DateTime CreatedAtUtc, DateTime? DispatchStartedAtUtc, DateTime? PublishedAtUtc,
    DateTime? AcknowledgedAtUtc, DateTime? CompletedAtUtc, int? ReservedControllerId, Guid? ReservedTicketId,
    DateTime? ReconciledAtUtc, Guid? ReconciledBy, int RetryCount, string? Source, int? AckLatencyMs, int? DurationSeconds);

public sealed record MembershipSummaryData(LiveMemberships Live, MembershipPeriodData Period);
public sealed record LiveMemberships(Dictionary<string, int> Memberships, int SubscriberVehiclesInside);
public sealed record MembershipPeriodData(IEnumerable<MembershipActivity> Lifecycle, decimal MembershipRevenue, int? ExpirationEvents);
public sealed record MembershipActivity(MembershipAction Action, int Count, decimal Revenue, DrillDown DrillDown, DrillDown Payments, int PaymentCount);
public sealed record MembershipEvent(Guid Id, Guid MembershipId, MembershipAction Action, Guid PricingSchemeId,
    string PricingSchemeName, DateTime PerformedAtUtc, Guid PerformedByUserId, DateTimeOffset PeriodStart,
    DateTimeOffset EndDate, Guid? PaymentId, decimal? Amount);
public sealed record MemberRow(Guid Id, string Name, Guid PricingSchemeId, string Plan, string VehicleNumber,
    DateTimeOffset CreatedAt, DateTimeOffset EndDate, string Status);
public sealed record MemberDetail(MemberRow Membership, int VehiclesInside);
public sealed record MembershipAnalyticsData(Interval Granularity, IEnumerable<PlanActivity> Breakdown, MembershipPoint[] Points,
    int SubscriberEntries, int SubscriberExits, int SubscribersInside, int? ExpirationTrend);
public sealed record PlanActivity(Guid PricingSchemeId, string Name, int Active, DrillDown ActiveDrillDown,
    IEnumerable<LifecycleCount> Lifecycle, decimal ConfirmedRevenue, DrillDown Payments);
public sealed record MembershipPoint(DateTime FromUtc, DateTime ToUtc, IEnumerable<LifecycleCount> Lifecycle);
public sealed record LifecycleCount(MembershipAction Action, int Count, DrillDown DrillDown);

public sealed record FinanceSeries(Interval Granularity, FinancePoint[] Points, RevenueComparison Comparison);
public sealed record RevenueComparison(Comparison BaseRevenue, Comparison SanctionRevenue, Comparison MembershipRevenue,
    Comparison TotalConfirmedRevenue, Comparison Settlements);
public sealed record FinancePoint(DateTime FromUtc, DateTime ToUtc, RevenueSeries Values, DrillDown Payments,
    DrillDown Settlements, IEnumerable<CategoryLink> Categories);
public sealed record CategoryLink(PaymentCategory Category, DrillDown DrillDown);
public sealed record RevenueSeries(decimal BaseRevenue, decimal SanctionRevenue, decimal MembershipRevenue, decimal Settlements)
{
    public decimal TotalConfirmedRevenue => BaseRevenue + SanctionRevenue + MembershipRevenue;
}

public sealed record DashboardAlert(string AlertId, string AlertType, string Title, string Severity, string ReasonCode,
    DateTime? OccurredAtUtc, DateTime DetectedAtUtc, string RelatedEntityType, Guid? RelatedEntityId, string Classification,
    DrillDown DrillDown);
public sealed record DashboardEvent(string EventId, string EventType, DateTime? OccurredAtUtc, string EntityType,
    Guid EntityId, Guid? GateId, Guid? UserId, GateOperationStatus? Status, string Evidence, decimal? Amount,
    string? Currency, DrillDown DrillDown);
