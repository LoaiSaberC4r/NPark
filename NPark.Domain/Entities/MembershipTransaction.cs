namespace NPark.Domain.Entities;

public sealed class MembershipTransaction
{
    private MembershipTransaction() { }

    internal MembershipTransaction(MembershipHistory history, Guid? gateId)
    {
        History = history;
        MembershipHistoryId = history.Id;
        MembershipId = history.MembershipId;
        RequestId = history.RequestId;
        TransactionType = history.Action;
        Amount = history.PricingSchemePrice;
        ReceivedByUserId = history.PerformedByUserId;
        PaymentConfirmedAtUtc = history.PerformedAtUtc;
        BusinessDate = history.BusinessDate;
        GateId = gateId;
    }

    public Guid Id { get; private init; } = Guid.NewGuid();
    public Guid MembershipHistoryId { get; private init; }
    public MembershipHistory History { get; private init; } = null!;
    public Guid MembershipId { get; private init; }
    public Guid RequestId { get; private init; }
    public MembershipAction TransactionType { get; private init; }
    public decimal Amount { get; private init; }
    public Guid ReceivedByUserId { get; private init; }
    public Guid? GateId { get; private init; }
    public DateTime PaymentConfirmedAtUtc { get; private init; }
    public DateOnly BusinessDate { get; private init; }
    public Guid? SettlementId { get; private set; }
    public DateTime? SettledAtUtc { get; private set; }

    internal void Settle(MembershipSettlement batch)
    {
        if (SettlementId != null)
            throw new InvalidOperationException("This payment is already settled.");
        SettlementId = batch.Id;
        SettledAtUtc = batch.SettledAtUtc;
    }
}
