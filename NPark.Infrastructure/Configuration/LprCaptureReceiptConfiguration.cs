using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NPark.Domain.Entities;

namespace NPark.Infrastructure.Configuration;

internal sealed class LprCaptureReceiptConfiguration : IEntityTypeConfiguration<LprCaptureReceipt>
{
    public void Configure(EntityTypeBuilder<LprCaptureReceipt> builder)
    {
        builder.ToTable("LprCaptureReceipts");
        builder.HasKey(x => x.CaptureId);
        builder.Property(x => x.CaptureId).ValueGeneratedNever();
        builder.Property(x => x.DeviceId).HasMaxLength(64).UseCollation("Latin1_General_100_BIN2");
        builder.Property(x => x.PlateHash).HasMaxLength(64).IsUnicode(false);
        builder.Property(x => x.Disposition).HasMaxLength(32);
        builder.Property(x => x.Mode).HasMaxLength(16);
        builder.Property(x => x.ReasonCode).HasMaxLength(100);
        builder.HasIndex(x => new { x.DeviceId, x.ExternalId }).IsUnique().HasFilter("[ExternalId] IS NOT NULL");
        builder.HasIndex(x => new { x.DeviceId, x.GateId, x.PlateHash, x.ReceivedAtUtc });
        builder.HasOne<GateOperation>().WithMany().HasForeignKey(x => x.OperationId).OnDelete(DeleteBehavior.Restrict);
    }
}
