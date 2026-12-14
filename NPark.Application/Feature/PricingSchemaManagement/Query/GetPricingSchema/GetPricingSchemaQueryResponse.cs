using NPark.Domain.Enums;

namespace NPark.Application.Feature.PricingSchemaManagement.Query.GetPricingSchema
{
    public class GetPricingSchemaQueryResponse
    {
        public PricingSchemeType PricingSchemeType { get; set; }
        public decimal Price { get; set; }
        public DurationType DurationType { get; set; }
        public int DurationValue { get; set; }
        public Guid Id { get; set; }
        public string Name { get; set; } = string.Empty;
    }
}