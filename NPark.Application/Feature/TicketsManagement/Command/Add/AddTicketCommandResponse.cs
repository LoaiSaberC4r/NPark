namespace NPark.Application.Feature.TicketsManagement.Command.Add;

public sealed record AddTicketCommandResponse
{
    public Guid EntryRequestId { get; init; }
    public Guid OperationId { get; init; }
    public string CommandId { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public string EntryStatus { get; init; } = string.Empty;
    public bool IsAutomatic { get; init; }
    public bool IsSubscriber { get; init; }
    public bool TicketIssued { get; init; }
    public bool PaymentConfirmed { get; init; }
    public decimal PaidAmount { get; init; }
    public bool RetryAllowed { get; init; }
    public string? ReasonCode { get; init; }
    public string? ReasonMessage { get; init; }
    public DateOnly? ValidExitDate { get; init; }
    public string? EntryConfirmationStatus { get; init; }
    public bool? IsCashierCollected { get; init; }
    public byte[]? QrCode { get; init; }
    public Guid? TicketId { get; init; }
    public DateTime? CreatedAt { get; init; }
    public decimal? Price { get; init; }
    public string? TicketInfo { get; init; }
}
