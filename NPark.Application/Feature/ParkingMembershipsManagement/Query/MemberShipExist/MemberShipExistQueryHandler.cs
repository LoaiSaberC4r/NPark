using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using LinqKit;
using NPark.Application.Specifications;
using NPark.Domain.Entities;

namespace NPark.Application.Feature.ParkingMembershipsManagement.Query.MemberShipExist
{
    internal sealed class MemberShipExistQueryHandler
        : IQueryHandler<MemberShipExistQuery, MemberShipExistQueryResponse>
    {
        private readonly IGenericRepository<ParkingMemberships> _repository;

        public MemberShipExistQueryHandler(IGenericRepository<ParkingMemberships> repository)
        {
            _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        }

        public async Task<Result<MemberShipExistQueryResponse>> Handle(
            MemberShipExistQuery request,
            CancellationToken cancellationToken)
        {
            var searchValue = ParkingMemberships.NormalizeCard(request.SearchValue);
            if (searchValue == null)
                return Result<MemberShipExistQueryResponse>.Ok(new() { IsExist = false });

            var matches = VehicleNumberComparison.Exact<ParkingMemberships>(x => x.VehicleNumber, searchValue)
                .Or(x => x.CardNumber != null && x.CardNumber == searchValue);
            var exists = await _repository.IsExistAsync(matches, cancellationToken);

            return Result<MemberShipExistQueryResponse>.Ok(new MemberShipExistQueryResponse
            {
                IsExist = exists
            });
        }
    }
}
