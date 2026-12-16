using BuildingBlock.Application.Abstraction;
using NPark.Domain.Enums;

namespace NPark.Application.Feature.PricingSchemaManagement.Command.Add
{
    public sealed record AddPricingSchemaCommand : ITransactionalCommand
    {
        public string Name { get; init; } = string.Empty;
        public DurationType DurationType { get; init; }
        public TimeSpan? StartTime { get; init; }
        public TimeSpan? EndTime { get; init; }
        public Guid? CategoryId { get; init; }
        public decimal Price { get; init; }
        public PricingSchemeType? PricingSchemeType { get; init; }
        public bool? IsEnterPriceSchema { get; init; }
        public bool? IsRepeated { get; init; }
        public int? TotalDays { get; init; }
        public int? TotalHours { get; init; }

        internal PricingSchemeType ResolveType() => PricingSchemeType
            ?? (IsRepeated == true ? Domain.Enums.PricingSchemeType.Exit : Domain.Enums.PricingSchemeType.Subscription);
    }
}
