using NPark.Domain.Enums;
using Microsoft.AspNetCore.Http;

namespace NPark.Application.Feature.ParkingMembershipsManagement.Command.Add
{
    public sealed record AddParkingMembershipCommand : IMembershipCommand<MembershipReceipt>
    {
        public Guid RequestId { get; init; }
        public decimal? ExpectedAmount { get; init; }
        public DurationType? ExpectedDurationType { get; init; }
        public int? ExpectedDurationValue { get; init; }
        public bool PaymentConfirmed { get; init; }
        public string Name { get; init; } = string.Empty;
        public string Phone { get; init; } = string.Empty;
        public string NationalId { get; init; } = string.Empty;
        public List<IFormFile>? VehicleImage { get; init; }
        public string VehicleNumber { get; init; } = string.Empty;
        public string CardNumber { get; init; } = string.Empty;
        public Guid PricingSchemeId { get; init; }
    }
}