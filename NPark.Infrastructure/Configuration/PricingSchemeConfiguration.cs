using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NPark.Domain.Entities;

namespace NPark.Infrastructure.Configuration
{
    public class PricingSchemeConfiguration : IEntityTypeConfiguration<PricingScheme>
    {
        public void Configure(EntityTypeBuilder<PricingScheme> builder)
        {
            builder.ToTable("PricingSchemes", table =>
            {
                table.HasCheckConstraint("CK_PricingSchemes_Type", "[PricingSchemeType] IN (1, 2, 3)");
                table.HasCheckConstraint("CK_PricingSchemes_CategoryFields", """
                    ([PricingSchemeType] = 1 AND [IsEnterPriceSchema] = 1 AND [IsRepeated] = 0
                        AND [Salary] > 0 AND [DurationType] = 1 AND [TotalDays] IS NOT NULL AND [TotalDays] = 1
                        AND [TotalHours] IS NULL AND [StartTime] IS NULL AND [EndTime] IS NULL)
                    OR ([PricingSchemeType] = 2 AND [IsEnterPriceSchema] = 0 AND [IsRepeated] = 0 AND [Salary] >= 0
                        AND (([DurationType] = 1 AND [TotalDays] IS NOT NULL AND [TotalDays] > 0 AND [TotalHours] IS NULL)
                          OR ([DurationType] = 2 AND [TotalHours] IS NOT NULL AND [TotalHours] > 0 AND [TotalDays] IS NULL)
                          OR ([DurationType] = 3 AND ([TotalDays] IS NULL OR [TotalDays] > 0) AND [TotalHours] IS NULL))
                        AND (([StartTime] IS NULL AND [EndTime] IS NULL)
                          OR ([StartTime] IS NOT NULL AND [EndTime] IS NOT NULL AND [EndTime] > [StartTime])))
                    OR ([PricingSchemeType] = 3 AND [IsEnterPriceSchema] = 0 AND [IsRepeated] = 1
                        AND [Salary] >= 0 AND [DurationType] = 2 AND [TotalHours] IS NOT NULL AND [TotalHours] > 0
                        AND [TotalDays] IS NULL AND [StartTime] IS NULL AND [EndTime] IS NULL)
                    """);
            });

            builder.HasKey(x => x.Id);

            builder.Property(x => x.Type)
                .HasColumnName("PricingSchemeType")
                .IsRequired();

            builder.Property(x => x.Name)
                .IsRequired()
                .HasMaxLength(100);

            builder.Property(x => x.DurationType)
                .IsRequired();

            builder.Property(x => x.StartTime)
                .IsRequired(false);

            builder.Property(x => x.EndTime)
                .IsRequired(false);

            builder.Property(x => x.Salary)
                .IsRequired()
                .HasColumnType("decimal(18,2)");

            builder.Property(x => x.IsRepeated)
                .IsRequired();

            builder.Property(x => x.TotalDays)
                .IsRequired(false);

            builder.Property(x => x.TotalHours)
                .IsRequired(false);

            builder.Property(x => x.IsEnterPriceSchema)
                .IsRequired()
                .HasDefaultValue(false);

            builder.HasOne(x => x.Category)
                .WithMany(x => x.PricingSchemes)
                .HasForeignKey(x => new { x.CategoryId, x.Type })
                .HasPrincipalKey(x => new { x.Id, x.Type })
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("FK_PricingSchemes_Category_Type");

            builder.HasIndex(x => new { x.CategoryId, x.Name })
                .IsUnique().HasFilter("[CategoryId] IS NOT NULL")
                .HasDatabaseName("UX_PricingSchemes_CategoryId_Name");

            builder.HasIndex(x => x.IsEnterPriceSchema);
            builder.HasIndex(x => x.IsRepeated);
            builder.HasIndex(x => x.Type);
        }
    }
}
