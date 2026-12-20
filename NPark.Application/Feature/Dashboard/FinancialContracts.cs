using NPark.Application.Feature.Finance;
using NPark.Domain.Entities;
using NPark.Domain.Enums;

namespace NPark.Application.Feature.Dashboard;

public sealed class Money
{
    public Guid SourceRecordId { get; init; }
    public Guid ReferenceId { get; init; }
    public PaymentCategory Category { get; init; }
    public PaymentSource? Source { get; init; }
    public Guid? CashierId { get; init; }
    public Guid? PaymentGateId { get; init; }
    public Guid? SupervisorId { get; init; }
    public Guid? SettlementId { get; init; }
    public SettlementState SettlementStatus { get; init; }
    public DateTime? ConfirmedAtUtc { get; init; }
    public DateTime? SettledAtUtc { get; init; }
    public decimal Amount { get; init; }
    public bool Ambiguous { get; init; }
    public bool Unattributed { get; init; }
    public bool Office { get; init; }
    public CustomerKind CustomerType { get; init; }
    public MembershipAction? Action { get; init; }
    public Guid? PricingSchemeId { get; init; }
    public Guid? EntryRequestId { get; init; }
    [System.ComponentModel.DataAnnotations.Schema.NotMapped, System.Text.Json.Serialization.JsonIgnore]
    public bool ShowDetails { get; set; } = true;
    [System.ComponentModel.DataAnnotations.Schema.NotMapped, System.Text.Json.Serialization.JsonIgnore]
    public bool ShowReceipt { get; set; } = true;
    public DrillDown? Related => !ShowDetails ? null : Category == PaymentCategory.Membership
        ? new(DashboardResource.Membership, new(), ReferenceId)
        : Source == PaymentSource.PendingEntry && EntryRequestId is Guid id
            ? new(DashboardResource.EntryRequest, new(), id)
            : Source is PaymentSource.Ticket or PaymentSource.Archive or PaymentSource.Sanction
                ? new(DashboardResource.Ticket, new(), ReferenceId) : null;
    public DrillDown Payment => new(DashboardResource.Payments, new MoneyFilters(PaymentCategory: Category, SourceRecordId: SourceRecordId));
    public DrillDown? Settlement => SettlementId == null || !ShowReceipt ? null :
        new(DashboardResource.Settlements, new MoneyFilters(SettlementId: SettlementId));
    public DrillDown? Cashier => ShowDetails && CashierId is Guid id ? new(DashboardResource.Employee, new(), id) : null;
    public DrillDown? Supervisor => ShowDetails && SupervisorId is Guid id ? new(DashboardResource.Employee, new(), id) : null;
    public DrillDown? Gate => ShowDetails && PaymentGateId is Guid id ? new(DashboardResource.Gate, new(), id) : null;
}

public sealed record ReceiptRow(Guid? SettlementId, DateTime? SettledAtUtc, Guid? SupervisorId, int LineCount,
    decimal Amount, DrillDown DrillDown, DrillDown? Supervisor, DrillDown IncludedPayments, DrillDown FullReceipt);
public sealed record BalanceRow(Guid? CashierId, Guid? PaymentGateId, int BaseCount, decimal BaseAmount,
    int SanctionCount, decimal SanctionAmount, int MembershipCount, decimal MembershipAmount, DrillDown DrillDown)
{
    public decimal TotalAmount => BaseAmount + SanctionAmount + MembershipAmount;
    public int TransactionCount => BaseCount + SanctionCount + MembershipCount;
}
public sealed record FinancialProfile(Guid Id, string Name, Guid RoleId, string Role, int TransactionCount,
    decimal ConfirmedRevenue, int OutstandingCount, decimal OutstandingAmount, decimal SettledAmount,
    decimal UnresolvedAmount, decimal SupervisorReceipts);
public sealed record FinanceGroup<T>(T Key, int Count, decimal Amount, DrillDown DrillDown);
public sealed record FinanceBreakdown(IReadOnlyList<FinanceGroup<PaymentCategory>> ByCategory,
    IReadOnlyList<FinanceGroup<CustomerKind>> ByCustomer, IReadOnlyList<FinanceGroup<Guid?>> ByCashier,
    IReadOnlyList<FinanceGroup<Guid?>> ByPaymentGate, IReadOnlyList<FinanceGroup<bool>> ByOffice,
    IReadOnlyList<FinanceGroup<Guid?>> BySupervisor, IReadOnlyList<FinanceGroup<SettlementState>> BySettlementState);
public sealed record PaymentCohort(SettlementState State, decimal Amount, int TransactionCount, DrillDown DrillDown);
public sealed record SettlementActivity(decimal Amount, int SettlementCount, int LineCount, FinanceBreakdown Breakdown);
public sealed record FinanceSummary(decimal BaseRevenue, decimal SanctionRevenue, decimal MembershipRevenue,
    decimal TotalConfirmedRevenue, int TransactionCount, int AmbiguousCount, int ExcludedUndatedAllDates,
    decimal ExcludedUndatedAmount, decimal VisitorRevenue, decimal SubscriberParkingRevenue, decimal OfficePayments,
    decimal NewMembershipPayments, decimal RenewalPayments, decimal UnattributedRevenue, PaymentCohort[] PaymentCohort,
    FinanceBreakdown Breakdown, SettlementActivity SettlementActivity, int OutstandingCount, decimal OutstandingAmount);
