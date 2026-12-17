using NPark.Application.Services;
using NPark.Application.Feature.Finance;
using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using NPark.Application.Specifications.TicketSpecification;
using NPark.Domain.Entities;

namespace NPark.Application.Feature.TicketsManagement.Query.GetTicketForExitGate
{
    public sealed class GetTicketForExitGateQueryHandler : IQueryHandler<GetTicketForExitGateQuery, GetTicketForExitGateQueryResponse>
    {
        private readonly ParkingBusinessClock _clock;
        private readonly OperationalGateAccess _access;
        private readonly IGenericRepository<TicketArchive> _repo;

        public GetTicketForExitGateQueryHandler(IGenericRepository<TicketArchive> repository, ParkingBusinessClock clock, OperationalGateAccess access)
        {
            _access = access;
            _clock = clock;
            _repo = repository ?? throw new ArgumentNullException(nameof(repository));
        }

        public async Task<Result<GetTicketForExitGateQueryResponse>> Handle(GetTicketForExitGateQuery request, CancellationToken cancellationToken)
        {
            if ((await _access.CurrentAsync(GatePurpose.Read, cancellationToken))?.Gate.Id is not Guid gate)
                return Result<GetTicketForExitGateQueryResponse>.Fail(FinanceAccess.Denied);
            var spec = new TicketsCreatedTodayForExitGateSpec(gate, _clock.LocalNow.Date);
            var ticketsInfo = await _repo.ListWithSpecAsync(spec, cancellationToken);
            var result = new GetTicketForExitGateQueryResponse
            {
                TicketInfo = ticketsInfo
            };
            result.TotalPrice = result.TicketInfo.Sum(x => x.Price);
            return Result<GetTicketForExitGateQueryResponse>
                .Ok(result);
        }
    }
}