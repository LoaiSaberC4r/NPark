using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NPark.Domain.Entities;

namespace NPark.Infrastructure.Configuration;

public sealed class PricingSchemeCategoryConfiguration : IEntityTypeConfiguration<PricingSchemeCategory>
{
    public void Configure(EntityTypeBuilder<PricingSchemeCategory> builder)
    {
        builder.ToTable("PricingSchemeCategories", table =>
            table.HasCheckConstraint("CK_PricingSchemeCategories_Type", "[PricingSchemeType] IN (1, 2, 3)"));
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Type).HasColumnName("PricingSchemeType").IsRequired();
        builder.Property(x => x.Name).HasMaxLength(100).IsRequired();
        builder.HasIndex(x => new { x.Type, x.Name }).IsUnique()
            .HasDatabaseName("UX_PricingSchemeCategories_Type_Name");
    }
}
