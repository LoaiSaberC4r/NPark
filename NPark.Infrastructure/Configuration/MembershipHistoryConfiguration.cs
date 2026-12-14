using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NPark.Domain.Entities;

namespace NPark.Infrastructure.Configuration;

internal sealed class MembershipHistoryConfiguration : IEntityTypeConfiguration<MembershipHistory>
{
    public void Configure(EntityTypeBuilder<MembershipHistory> b)
    {
        b.ToTable("MembershipHistory", table =>
        {
            table.UseSqlOutputClause(false);
            table.HasCheckConstraint("CK_MembershipHistory_Period",
                "[NewEndDate] > [PeriodStartDate] AND [PricingSchemePrice] >= 0 AND [DurationValue] > 0 AND [DurationType] IN (1,2,3) " +
                "AND (([Action] = 1 AND [PreviousEndDate] IS NULL AND [PreviousPricingSchemeId] IS NULL) OR " +
                "([Action] = 2 AND [PreviousEndDate] IS NOT NULL AND [PreviousPricingSchemeId] IS NOT NULL AND [PeriodStartDate] >= [PreviousEndDate]))");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Fingerprint).HasMaxLength(64).IsUnicode(false);
        b.Property(x => x.MemberName).HasMaxLength(100);
        b.Property(x => x.PricingSchemeName).HasMaxLength(100);
        b.Property(x => x.PreviousPricingSchemeName).HasMaxLength(100);
        b.Property(x => x.PricingSchemePrice).HasPrecision(18, 2);
        b.Property(x => x.PerformedByName).HasMaxLength(200);
        b.Property(x => x.PerformedAtUtc).HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
        b.HasOne<ParkingMemberships>().WithMany().HasForeignKey(x => x.MembershipId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<PricingScheme>().WithMany().HasForeignKey(x => x.PricingSchemeId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<PricingScheme>().WithMany().HasForeignKey(x => x.PreviousPricingSchemeId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.PerformedByUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.RequestId).IsUnique();
        b.HasIndex(x => x.MembershipId).HasFilter("[Action] = 1").IsUnique();
        b.HasIndex(x => new { x.MembershipId, x.PerformedAtUtc });
        b.HasIndex(x => new { x.BusinessDate, x.PerformedAtUtc });
    }
}

internal sealed class MembershipTransactionConfiguration : IEntityTypeConfiguration<MembershipTransaction>
{
    public void Configure(EntityTypeBuilder<MembershipTransaction> b)
    {
        b.ToTable("MembershipTransactions", table =>
        {
            table.UseSqlOutputClause(false);
            table.HasCheckConstraint("CK_MembershipTransactions_Payment",
                "[Amount] > 0 AND [TransactionType] IN (1,2) AND (([SettlementId] IS NULL AND [SettledAtUtc] IS NULL) " +
                "OR ([SettlementId] IS NOT NULL AND [SettledAtUtc] IS NOT NULL))");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Amount).HasPrecision(18, 2);
        b.Property(x => x.PaymentConfirmedAtUtc).HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
        b.Property(x => x.SettledAtUtc).HasConversion(v => v, v => v.HasValue ? DateTime.SpecifyKind(v.Value, DateTimeKind.Utc) : (DateTime?)null);
        b.HasOne(x => x.History).WithOne(x => x.Payment).HasForeignKey<MembershipTransaction>(x => x.MembershipHistoryId)
            .OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ParkingMemberships>().WithMany().HasForeignKey(x => x.MembershipId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.ReceivedByUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ParkingGate>().WithMany().HasForeignKey(x => x.GateId).OnDelete(DeleteBehavior.Restrict);
        b.Property(x => x.SettlementId).IsConcurrencyToken();
        b.HasIndex(x => x.RequestId).IsUnique();
        b.HasIndex(x => x.PaymentConfirmedAtUtc);
        b.HasIndex(x => new { x.BusinessDate, x.TransactionType });
        b.HasIndex(x => new { x.ReceivedByUserId, x.SettlementId, x.BusinessDate });
        b.HasIndex(x => new { x.GateId, x.SettlementId, x.BusinessDate });
    }
}
