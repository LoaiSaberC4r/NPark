using NPark.Domain.Enums;

namespace NPark.Application.Feature.PricingSchemaManagement.Query.GetAll
{
    public sealed record GetAllPricingSchemaQueryResponse
    {
        public PricingSchemeType PricingSchemeType { get; set; }
        public Guid? CategoryId { get; set; }
        public string? CategoryName { get; set; }
        public Guid Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public DurationType DurationType { get; set; }
        public TimeSpan? StartTime { get; set; }
        public TimeSpan? EndTime { get; set; }
        public decimal Price { get; set; }
        public bool IsRepeated { get; set; }
        public int? TotalDays { get; set; }
        public int? TotalHours { get; set; }
        public bool IsEnterPriceSchema { get; set; }
    }
}