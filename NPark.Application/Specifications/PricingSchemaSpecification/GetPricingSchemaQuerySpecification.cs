using BuildingBlock.Domain.Specification;
using NPark.Application.Feature.PricingSchemaManagement.Query.GetPricingSchema;
using NPark.Domain.Entities;
using NPark.Domain.Enums;

namespace NPark.Application.Specifications.PricingSchemaSpecification
{
    public class GetPricingSchemaQuerySpecification : Specification<PricingScheme, GetPricingSchemaQueryResponse>
    {
        public GetPricingSchemaQuerySpecification()
        {
            AddCriteria(x => x.Type == PricingSchemeType.Subscription);

            Select(x => new GetPricingSchemaQueryResponse
            {
                PricingSchemeType = x.Type,
                Id = x.Id,
                Name = x.Name,
                Price = x.Salary,
                DurationType = x.DurationType,
                DurationValue = x.DurationType == DurationType.Years ? 1 :
                    x.DurationType == DurationType.Days ? x.TotalDays ?? 0 : x.TotalHours ?? 0,
            });
        }
    }
}