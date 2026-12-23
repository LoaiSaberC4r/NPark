using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NPark.Domain.Entities;

namespace NPark.Infrastructure.Configuration
{
    public class ParkingMembershipsConfiguration : IEntityTypeConfiguration<ParkingMemberships>
    {
        public void Configure(EntityTypeBuilder<ParkingMemberships> builder)
        {
            // Match the UTF-16 whitespace trimmed by string.Trim() on direct database writes, too.
            const string whitespace = "9,10,11,12,13,32,133,160,5760,8192,8193,8194,8195,8196,8197,8198,8199,8200,8201,8202,8232,8233,8239,8287,12288";
            builder.ToTable("ParkingMemberships", table => table.HasCheckConstraint("CK_ParkingMemberships_Card",
                "[CardNumber] IS NULL OR (DATALENGTH([CardNumber]) > 0 AND " +
                $"UNICODE(LEFT([CardNumber],1)) NOT IN ({whitespace}) AND UNICODE(RIGHT([CardNumber],1)) NOT IN ({whitespace}))"));
            builder.HasKey(x => x.Id);
            builder.Property(x => x.Name).IsRequired().HasMaxLength(100);
            builder.Property(x => x.Phone).IsRequired().HasMaxLength(15);
            builder.Property(x => x.NationalId).IsRequired();

            builder.Property(x => x.VehicleNumber).IsRequired().HasMaxLength(20);
            builder.Property(x => x.CardNumber).HasMaxLength(ParkingMemberships.MaxCardLength)
                .UseCollation("Latin1_General_100_CI_AS_KS_WS").IsRequired(false);
            builder.HasIndex(x => x.CardNumber).IsUnique().HasFilter("[CardNumber] IS NOT NULL");
            builder.Property(x => x.CreatedAt).IsRequired();
            builder.Property(x => x.EndDate).IsRequired().IsConcurrencyToken();
            builder.Property(x => x.ModifiedOnUtc).IsConcurrencyToken();
            builder.HasOne(x => x.PricingScheme)
                   .WithMany(x => x.ParkingMemberships)
                   .HasForeignKey(x => x.PricingSchemeId)
                   .OnDelete(DeleteBehavior.Restrict);

            builder.HasMany(x => x.Attachments)
                   .WithOne(x => x.ParkingMemberships)
                   .HasForeignKey(x => x.ParkingMembershipsId);
        }
    }
}