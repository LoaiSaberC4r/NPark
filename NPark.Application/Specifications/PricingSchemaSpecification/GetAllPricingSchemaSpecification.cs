using BuildingBlock.Domain.Specification;
using NPark.Application.Feature.PricingSchemaManagement.Query.GetAll;
using NPark.Domain.Entities;

namespace NPark.Application.Specifications.PricingSchemaSpecification
{
    public class GetAllPricingSchemaSpecification : Specification<PricingScheme, GetAllPricingSchemaQueryResponse>
    {
        public GetAllPricingSchemaSpecification(GetAllPricingSchemaQuery request)
        {
            if (request.SearchText != null)
            {
                AddCriteria(x => x.Name.Contains(request.SearchText));
            }
            if (request.PricingSchemeType is { } type)
                AddCriteria(x => x.Type == type);

            if (request.CategoryId is { } categoryId)
                AddCriteria(x => x.CategoryId == categoryId);
            if (request.StandaloneOnly)
                AddCriteria(x => x.CategoryId == null);

            ApplyPaging(request.PageNumber, request.PageSize);
            if (request.OrderSort == BuildingBlock.Domain.Enums.OrderSort.Newest)
            {
                AddOrderByDescending(x => x.CreatedOnUtc);
                AddOrderByDescending(x => x.Id);
            }
            else
            {
                AddOrderBy(x => x.CreatedOnUtc);
                AddOrderBy(x => x.Id);
            }
            Select(x => new GetAllPricingSchemaQueryResponse
            {
                CategoryId = x.CategoryId,
                CategoryName = x.Category == null ? null : x.Category.Name,
                PricingSchemeType = x.Type,
                Id = x.Id,
                Name = x.Name,
                DurationType = x.DurationType,
                Price = x.Salary,
                EndTime = x.EndTime,
                StartTime = x.StartTime,
                IsRepeated = x.IsRepeated,
                TotalDays = x.TotalDays,
                TotalHours = x.TotalHours,
                IsEnterPriceSchema = x.IsEnterPriceSchema
            });
            UseNoTracking();
        }
    }
}
