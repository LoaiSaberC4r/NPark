using BuildingBlock.Domain.EntitiesHelper;

namespace NPark.Domain.Entities
{
    public sealed class OrderPricingSchema : Entity<Guid>
    {
        public Guid PricingSchemaId { get; private set; }
        public PricingScheme PricingScheme { get; private set; } = null!;
        public int Count { get; private set; }

        private OrderPricingSchema()
        { }

        public static OrderPricingSchema Create(PricingScheme pricingScheme, int count)
        {
            if (!pricingScheme.CanPriceExit())
                throw new ArgumentException("A valid exit pricing scheme is required.", nameof(pricingScheme));
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);

            return new OrderPricingSchema
            {
                PricingScheme = pricingScheme,
                PricingSchemaId = pricingScheme.Id,
                Count = count
            };
        }
    }
}
