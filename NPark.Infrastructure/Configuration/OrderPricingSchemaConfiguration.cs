using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NPark.Domain.Entities;

namespace NPark.Infrastructure.Configuration
{
    public sealed class OrderPricingSchemaConfiguration : IEntityTypeConfiguration<OrderPricingSchema>
    {
        public void Configure(EntityTypeBuilder<OrderPricingSchema> builder)
        {
            builder.ToTable("OrderPricingSchemas", table =>
                table.HasCheckConstraint("CK_OrderPricingSchemas_PositivePosition", "[Count] > 0"));
            builder.HasKey(x => x.Id);
            builder.Property(x => x.PricingSchemaId).IsRequired();
            builder.Property(x => x.Count).IsRequired();
            builder.HasIndex(x => x.Count).IsUnique();
            builder.HasOne(x => x.PricingScheme).WithMany().HasForeignKey(x => x.PricingSchemaId).OnDelete(DeleteBehavior.Restrict);
        }
    }
}
