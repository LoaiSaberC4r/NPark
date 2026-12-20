using NPark.Domain.Entities;

namespace NPark.Application.Abstraction;

public interface ILprReceiptLookup
{
    Task<IReadOnlyList<LprCaptureReceipt>> LockAndFindAsync(
        Guid externalId, Guid gateId, string receiptIdentity, CancellationToken ct);
}
