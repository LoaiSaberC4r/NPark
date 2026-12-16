using BuildingBlock.Domain.Specification;
using NPark.Domain.Entities;
using NPark.Domain.Enums;

namespace NPark.Application.Feature.PricingSchemaManagement.Command.CreateEnterPriceSchema
{
    internal sealed class EnterPriceSchemaByNameSpec : Specification<PricingScheme>
    {
        public EnterPriceSchemaByNameSpec(string name, Guid exceptId)
        {
            var normalizedName = name.Trim();

            AddCriteria(x =>
                x.CategoryId == null && x.Id != exceptId &&
                x.Type == PricingSchemeType.Entrance &&
                x.Name == normalizedName);
        }
    }
}