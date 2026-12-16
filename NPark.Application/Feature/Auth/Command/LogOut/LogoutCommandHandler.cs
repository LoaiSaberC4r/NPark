using BuildingBlock.Application.Abstraction;
using BuildingBlock.Domain.Results;
using NPark.Application.Services;

namespace NPark.Application.Feature.Auth.Command.LogOut;

internal sealed class LogoutCommandHandler(GateOccupancyService occupancy) : ICommandHandler<LogoutCommand>
{
    public Task<Result> Handle(LogoutCommand request, CancellationToken ct) => occupancy.LogoutAsync(ct);
}
