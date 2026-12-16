using BuildingBlock.Application.Abstraction;
using BuildingBlock.Domain.Results;
using NPark.Application.Services;
using NPark.Application.Shared.Dto;

namespace NPark.Application.Feature.Auth.Command.SelectGate;

internal sealed class SelectGateCommandHandler(GateOccupancyService occupancy)
    : ICommandHandler<SelectGateCommand, UserTokenDto>
{
    public Task<Result<UserTokenDto>> Handle(SelectGateCommand request, CancellationToken ct) =>
        occupancy.SelectAsync(request.GateId, ct);
}
