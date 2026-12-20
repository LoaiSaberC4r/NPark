using System.Text.Json.Serialization;
using NPark.Domain.Enums;

namespace NPark.Application.Feature.Dashboard;

public sealed class TicketSession
{
    public Guid TicketId { get; init; }
    public string RecordType { get; init; } = "";
    public string? TicketCode { get; init; }
    public Guid? EntryRequestId { get; init; }
    public string? VehicleNumber { get; init; }
    [JsonIgnore] public string? CardNumber { get; init; }
    public CustomerKind CustomerType { get; init; }
    public Guid? MembershipId { get; init; }
    public Guid EntryGateId { get; init; }
    public Guid? ExitGateId { get; init; }
    public Guid EntryEmployeeId { get; init; }
    public Guid? ExitEmployeeId { get; init; }
    public Guid? EntryOperationId { get; init; }
    public Guid? ExitOperationId { get; init; }
    public DateTimeOffset StartDate { get; init; }
    [JsonIgnore] public DateTime? EntryLocal { get; init; }
    [JsonIgnore] public DateTime? ExitLocal { get; init; }
    [JsonIgnore] public DateTime? IssueLocal { get; init; }
    public DateTime? EntryConfirmedAtUtc { get; init; }
    public DateTime? IssuedAtUtc { get; init; }
    public DateTime? ExitConfirmedAtUtc { get; init; }
    public DateTime? ArchivedAtUtc { get; init; }
    public bool LegacyEntry { get; init; }
    public bool LegacyExit { get; init; }
    public DateOnly? ValidExitDate { get; init; }
    public PriceType? PricingMode { get; init; }
    public decimal BasePrice { get; init; }
    public BasePaymentStatus BasePaymentStatus { get; init; }
    public Guid? BasePaymentCashierId { get; init; }
    public Guid? BasePaymentGateId { get; init; }
    public DateTime? BasePaymentConfirmedAtUtc { get; init; }
    [System.ComponentModel.DataAnnotations.Schema.NotMapped] public decimal ConfirmedBaseAmount { get; set; }
    [System.ComponentModel.DataAnnotations.Schema.NotMapped] public decimal ConfirmedSanctionAmount { get; set; }
    public decimal TotalCustomerPayments => ConfirmedBaseAmount + ConfirmedSanctionAmount;
    [System.ComponentModel.DataAnnotations.Schema.NotMapped] public SettlementState? SettlementStatus { get; set; }
    [System.ComponentModel.DataAnnotations.Schema.NotMapped] public Guid? BaseSettlementId { get; set; }
    public string LifecycleStatus { get; init; } = "";
    public bool Inside { get; init; }
    public double? DurationMinutes { get; init; }
    public DrillDown DrillDown => EntryRequestId is Guid id && RecordType == "PendingEntryRequest"
        ? new(DashboardResource.EntryRequest, new(), id) : new(DashboardResource.Ticket, new(), TicketId);
}
