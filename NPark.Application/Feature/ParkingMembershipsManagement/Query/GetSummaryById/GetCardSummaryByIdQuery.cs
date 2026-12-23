using BuildingBlock.Application.Abstraction;

namespace NPark.Application.Feature.ParkingMembershipsManagement.Query.GetSummaryById
{
    public sealed record GetCardSummaryByIdQuery : IMembershipReadQuery<GetCardSummaryByIdQueryResponse>
    {
        public string CardNumber { get; init; } = string.Empty;
    }
}