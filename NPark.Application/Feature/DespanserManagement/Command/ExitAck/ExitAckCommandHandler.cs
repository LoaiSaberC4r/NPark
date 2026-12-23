using BuildingBlock.Application.Abstraction;
using BuildingBlock.Domain.Results;

namespace NPark.Application.Feature.DespanserManagement.Command.ExitAck;

// This old, unscoped HTTP adapter has always returned the negative response. It has no
// trusted exit gate and must neither look up a ticket nor authorize a QR-based exit.
public sealed class ExitAckCommandHandler : ICommandHandler<ExitAckCommand, string>
{
    public Task<Result<string>> Handle(ExitAckCommand request, CancellationToken cancellationToken) =>
        Task.FromResult(Result<string>.Ok("7B01007D"));
}
