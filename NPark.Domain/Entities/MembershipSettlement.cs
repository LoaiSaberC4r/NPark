namespace NPark.Domain.Entities;

public sealed class MembershipSettlement
{
    private MembershipSettlement() { }

    public Guid Id { get; private init; } = Guid.NewGuid();
    public Guid? GateSettlementId { get; private init; }
    public Guid RequestId { get; private init; }
    public string Fingerprint { get; private init; } = null!;
    public Guid SupervisorUserId { get; private init; }
    public string SupervisorName { get; private init; } = null!;
    public Guid EmployeeUserId { get; private init; }
    public string EmployeeName { get; private init; } = null!;
    public Guid? GateId { get; private init; }
    public decimal TotalAmount { get; private init; }
    public int TransactionCount { get; private init; }
    public DateTime SettledAtUtc { get; private init; }
    public DateOnly BusinessDate { get; private init; }
    public IReadOnlyCollection<MembershipTransaction> Transactions { get; private init; } = new List<MembershipTransaction>();

    public static MembershipSettlement Confirm(Guid requestId, string fingerprint, Guid supervisorId, string supervisorName,
        Guid? gateId, User employee, DateTime utc, DateOnly date, List<MembershipTransaction> payments,
        Guid? gateSettlementId = null)
    {
        if (payments.Count == 0 || payments.Select(x => x.Id).Distinct().Count() != payments.Count ||
            payments.Any(x => x.ReceivedByUserId != employee.Id || x.GateId != gateId || x.Amount <= 0 || x.SettlementId != null))
            throw new InvalidOperationException("Invalid membership settlement selection.");

        var batch = new MembershipSettlement
        {
            GateSettlementId = gateSettlementId, RequestId = requestId, Fingerprint = fingerprint, GateId = gateId,
            SupervisorUserId = supervisorId, SupervisorName = supervisorName,
            EmployeeUserId = employee.Id, EmployeeName = employee.Name,
            TotalAmount = payments.Sum(x => x.Amount), TransactionCount = payments.Count,
            SettledAtUtc = utc, BusinessDate = date, Transactions = payments.ToList()
        };
        foreach (var payment in payments)
            payment.Settle(batch);
        return batch;
    }
}
