namespace NPark.Application.Feature.ParkingMembershipsManagement.Query.GetMembershipExpireNextSevenDays
{
    public sealed record GetMembershipExpireNextSevenDaysQueryResponse
    {
        public string Name { get; set; } = string.Empty;
        public Guid Id { get; set; }

        public string Phone { get; set; } = string.Empty;
        public string NationalId { get; set; } = string.Empty;
        public string VehicleNumber { get; set; } = string.Empty;
        public string CardNumber { get; set; } = string.Empty;
        public Guid PricingSchemeId { get; set; }
        public string PricingSchemeName { get; set; } = null!;
        public Guid? PricingCategoryId { get; set; }
        public string? PricingCategoryName { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime EndDate { get; set; }
    }
}