using System.ComponentModel.DataAnnotations.Schema;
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
    public Guid? ComponentSettlementId { get; init; }
    public Guid? GateSettlementId { get; init; }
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
    public PriceType? PricingMode { get; init; }
    [NotMapped] public DateOnly? BusinessDate { get; set; }
    public PaymentDateQuality DateQuality => ConfirmedAtUtc.HasValue
        ? PaymentDateQuality.Confirmed : PaymentDateQuality.MissingConfirmation;
    [NotMapped] public DrillDown? Related { get; set; }
    [NotMapped] public DrillDown? EntryRequest { get; set; }
    [NotMapped] public DrillDown? Payment { get; set; }
    [NotMapped] public DrillDown? Settlement { get; set; }
    [NotMapped] public DrillDown? Cashier { get; set; }
    [NotMapped] public DrillDown? Supervisor { get; set; }
    [NotMapped] public DrillDown? Gate { get; set; }
}

public enum PaymentDateQuality { Confirmed, MissingConfirmation }

// Counts refer to source transactions even when the page contains groups or receipts.
public sealed record FinancialTotals(int BaseCount, decimal BaseAmount, int SanctionCount, decimal SanctionAmount,
    int MembershipCount, decimal MembershipAmount, int SettledCount, decimal SettledAmount,
    int UnsettledCount, decimal UnsettledAmount, int UnresolvedCount, decimal UnresolvedAmount,
    int? GroupCount = null, bool IsSettlementActivity = false)
{
    public int TransactionCount => BaseCount + SanctionCount + MembershipCount;
    public decimal TotalAmount => BaseAmount + SanctionAmount + MembershipAmount;
    public decimal? ConfirmedRevenue => IsSettlementActivity ? null : TotalAmount;
    public decimal? ReceiptAmount => IsSettlementActivity ? TotalAmount : null;
}

public sealed record SanctionTicketRow(Guid TicketId, int TransactionCount, decimal Amount, DateTime? LastConfirmedAtUtc,
    DrillDown Payments, DrillDown? Ticket);
public sealed record SanctionAnalytics(int TicketsWithConfirmedSanctionsCount, int ConfirmedSanctionTransactionsCount,
    decimal TotalConfirmedSanctionRevenue, decimal? AverageSanctionRevenuePerTicket,
    decimal? AverageSanctionRevenuePerTransaction, DrillDown Tickets, DrillDown Transactions, PaymentCohort[] BySettlementState);
public sealed record EmployeePerformance(Guid EmployeeId, string? Name, int TransactionCount, decimal Amount, DrillDown DrillDown);
public sealed record MembershipPayments(int CreationCount, int RenewalCount, PaymentCohort[] BySettlementState);
public sealed record ReceiptRow(Guid? SettlementId, DateTime? SettledAtUtc, Guid? SupervisorId, int LineCount,
    decimal Amount, DrillDown DrillDown, DrillDown? Supervisor, DrillDown? IncludedPayments, DrillDown FullReceipt,
    int IncludedPaymentCount, decimal IncludedPaymentAmount);
public sealed record BalanceRow(Guid? CashierId, Guid? PaymentGateId, int BaseCount, decimal BaseAmount,
    int SanctionCount, decimal SanctionAmount, int MembershipCount, decimal MembershipAmount, DrillDown DrillDown,
    int SettledCount, decimal SettledAmount, int UnsettledCount, decimal UnsettledAmount,
    int UnresolvedCount, decimal UnresolvedAmount, string? CashierName, int? GateNumber)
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
    FinanceBreakdown Breakdown, SettlementActivity SettlementActivity, int OutstandingCount, decimal OutstandingAmount,
    SanctionAnalytics? Sanctions, MembershipPayments? MembershipPayments,
    EmployeePerformance? TopCashier, EmployeePerformance? TopSupervisor, EmployeePerformance? TopSanctionSupervisor);
