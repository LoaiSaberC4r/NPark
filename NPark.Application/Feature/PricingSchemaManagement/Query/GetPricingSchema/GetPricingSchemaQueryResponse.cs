using NPark.Domain.Enums;

namespace NPark.Application.Feature.PricingSchemaManagement.Query.GetPricingSchema
{
    public class GetPricingSchemaQueryResponse
    {
        public PricingSchemeType PricingSchemeType { get; set; }
        public Guid Id { get; set; }
        public string Name { get; set; } = string.Empty;
    }
}