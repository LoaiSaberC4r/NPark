using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NPark.Domain.Entities;

namespace NPark.Infrastructure.Configuration;

internal sealed class MembershipSettlementConfiguration : IEntityTypeConfiguration<MembershipSettlement>
{
    public void Configure(EntityTypeBuilder<MembershipSettlement> b)
    {
        b.ToTable("MembershipSettlements", table =>
        {
            table.UseSqlOutputClause(false);
            table.HasCheckConstraint("CK_MembershipSettlements_Total", "[TotalAmount] > 0 AND [TransactionCount] > 0");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Fingerprint).HasMaxLength(64).IsUnicode(false);
        b.Property(x => x.EmployeeName).HasMaxLength(200);
        b.Property(x => x.SupervisorName).HasMaxLength(200);
        b.Property(x => x.TotalAmount).HasPrecision(21, 2);
        b.Property(x => x.SettledAtUtc).HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
        b.HasOne<User>().WithMany().HasForeignKey(x => x.EmployeeUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.SupervisorUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ParkingGate>().WithMany().HasForeignKey(x => x.GateId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Transactions).WithOne().HasForeignKey(x => x.SettlementId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<GateSettlement>().WithMany().HasForeignKey(x => x.GateSettlementId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.RequestId).IsUnique();
        b.HasIndex(x => new { x.EmployeeUserId, x.SettledAtUtc });
        b.HasIndex(x => new { x.SupervisorUserId, x.SettledAtUtc });
        b.HasIndex(x => new { x.GateId, x.BusinessDate });
        b.HasIndex(x => x.BusinessDate);
    }
}
