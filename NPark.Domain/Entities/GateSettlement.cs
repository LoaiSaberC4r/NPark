namespace NPark.Domain.Entities;

// One handover. The receipt is a frozen representation, never a source of revenue.
public sealed class GateSettlement
{
    private GateSettlement() { }

    public Guid Id { get; private init; }
    public Guid RequestId { get; private init; }
    public string RequestFingerprint { get; private init; } = null!;
    public Guid GateId { get; private init; }
    public Guid SupervisorUserId { get; private init; }
    public DateTime SettledAtUtc { get; private init; }
    public DateOnly BusinessDate { get; private init; }
    public decimal TotalAmount { get; private init; }
    public int TransactionCount { get; private init; }
    public string ReceiptJson { get; private init; } = null!;

    public static GateSettlement Confirm(Guid id, Guid requestId, string fingerprint, Guid gateId,
        Guid supervisor, DateTime utc, DateOnly date, decimal amount, int count, string receipt)
    {
        if (id == Guid.Empty || requestId == Guid.Empty || gateId == Guid.Empty || supervisor == Guid.Empty ||
            utc.Kind != DateTimeKind.Utc || fingerprint.Length != 64 || amount <= 0 || count <= 0 ||
            string.IsNullOrWhiteSpace(receipt))
            throw new ArgumentException("Invalid gate settlement.");
        return new()
        {
            Id = id, RequestId = requestId, RequestFingerprint = fingerprint, GateId = gateId,
            SupervisorUserId = supervisor, SettledAtUtc = utc, BusinessDate = date, TotalAmount = amount,
            TransactionCount = count, ReceiptJson = receipt
        };
    }
}
