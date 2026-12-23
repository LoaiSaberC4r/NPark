using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NPark.Domain.Entities;

namespace NPark.Infrastructure.Configuration;

internal sealed class GateSettlementConfiguration : IEntityTypeConfiguration<GateSettlement>
{
    public void Configure(EntityTypeBuilder<GateSettlement> b)
    {
        b.ToTable("GateSettlements", table =>
        {
            table.UseSqlOutputClause(false);
            table.HasCheckConstraint("CK_GateSettlements_Receipt",
                "[TotalAmount] > 0 AND [TransactionCount] > 0 AND ISJSON([ReceiptJson]) = 1");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.RequestFingerprint).HasMaxLength(64).IsUnicode(false);
        b.Property(x => x.SettledAtUtc).HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
        b.Property(x => x.TotalAmount).HasPrecision(21, 2);
        b.HasIndex(x => x.RequestId).IsUnique();
        b.HasIndex(x => new { x.GateId, x.SupervisorUserId, x.SettledAtUtc });
        b.HasOne<User>().WithMany().HasForeignKey(x => x.SupervisorUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ParkingGate>().WithMany().HasForeignKey(x => x.GateId).OnDelete(DeleteBehavior.Restrict);
    }
}
