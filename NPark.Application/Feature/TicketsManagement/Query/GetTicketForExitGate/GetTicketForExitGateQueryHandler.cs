using NPark.Application.Services;
using Microsoft.AspNetCore.Http;
using NPark.Application.Abstraction.Security;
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
        private readonly IHttpContextAccessor _http;
        private readonly IGenericRepository<TicketArchive> _repo;

        public GetTicketForExitGateQueryHandler(IGenericRepository<TicketArchive> repository, ParkingBusinessClock clock, IHttpContextAccessor http)
        {
            _http = http;
            _clock = clock;
            _repo = repository ?? throw new ArgumentNullException(nameof(repository));
        }

        public async Task<Result<GetTicketForExitGateQueryResponse>> Handle(GetTicketForExitGateQuery request, CancellationToken cancellationToken)
        {
            if (!Guid.TryParse(_http.HttpContext?.User.FindFirst(JwtClaimTypesCustom.GateId)?.Value, out var gate) ||
                gate == Guid.Empty)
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