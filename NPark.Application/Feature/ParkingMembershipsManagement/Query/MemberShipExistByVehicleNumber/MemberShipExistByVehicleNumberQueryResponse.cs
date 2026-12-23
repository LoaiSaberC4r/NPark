namespace NPark.Application.Feature.ParkingMembershipsManagement.Query.MemberShipExistByVehicleNumber
{
    public sealed record class MemberShipExistByVehicleNumberQueryResponse
    {
        public bool IsExist { get; init; }
        public SubscriberSummary? Summary { get; init; }
    }

    public sealed record SubscriberSummary(string Name, string? CardNumber, string VehicleNumber, DateTime EndDate);
}