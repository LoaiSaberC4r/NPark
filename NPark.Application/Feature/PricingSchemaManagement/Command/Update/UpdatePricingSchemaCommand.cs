using System.Text.Json.Serialization;
using BuildingBlock.Application.Abstraction;
using NPark.Domain.Enums;

namespace NPark.Application.Feature.PricingSchemaManagement.Command.Update
{
    public sealed record UpdatePricingSchemaCommand : ITransactionalCommand
    {
        private Guid? _categoryId;

        // System.Text.Json only invokes the setter when the JSON member is present.
        public Guid? CategoryId
        {
            get => _categoryId;
            init
            {
                _categoryId = value;
                CategoryIdSpecified = true;
            }
        }

        [JsonIgnore]
        public bool CategoryIdSpecified { get; private init; }

        public Guid Id { get; set; }
        public string Name { get; set; } = string.Empty;

        public PricingSchemeType? PricingSchemeType { get; set; }
        public DurationType? DurationType { get; set; }
        public TimeSpan? StartTime { get; set; }
        public TimeSpan? EndTime { get; set; }

        public decimal Price { get; set; }
        public bool? IsRepeated { get; set; }

        public int? TotalDays { get; set; }
        public int? TotalHours { get; set; }

        public bool? IsEnterPriceSchema { get; set; }
    }
}
