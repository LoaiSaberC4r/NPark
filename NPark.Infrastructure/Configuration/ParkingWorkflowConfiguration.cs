using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NPark.Domain.Entities;
using NPark.Domain.Enums;

namespace NPark.Infrastructure.Configuration;

internal sealed class GateOperationConfiguration : IEntityTypeConfiguration<GateOperation>
{
    public void Configure(EntityTypeBuilder<GateOperation> builder)
    {
        builder.ToTable("GateOperations", table =>
            table.HasCheckConstraint("CK_GateOperations_Controller", "[ControllerId] BETWEEN 1 AND 65535 AND [CommandId] > 0"));
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.CommandId).HasDefaultValueSql("NEXT VALUE FOR [GateCommandIds]").ValueGeneratedOnAdd();
        builder.Property(x => x.Source).HasMaxLength(24);
        builder.Property(x => x.CompletionMode).HasDefaultValue(GateOperationCompletionMode.Hardware);
        builder.Property(x => x.RowVersion).IsRowVersion();
        builder.Property(x => x.ReconciliationEvidence).HasMaxLength(500);
        builder.Property(x => x.ErrorCode).HasMaxLength(64);
        builder.HasOne<PendingEntryRequest>().WithMany().HasForeignKey(x => x.EntryRequestId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => new { x.EntryRequestId, x.EntryAttemptKey }).IsUnique()
            .HasFilter("[EntryRequestId] IS NOT NULL AND [EntryAttemptKey] IS NOT NULL");
        builder.HasIndex(x => x.CommandId).IsUnique();
        builder.HasIndex(x => new { x.TicketIdSnapshot, x.Type });
        builder.HasIndex(x => x.ControllerId);
        builder.HasIndex(x => new { x.Status, x.CreatedAtUtc });
        builder.HasIndex(x => x.ReservedTicketId).IsUnique().HasFilter("[ReservedTicketId] IS NOT NULL");
        builder.HasIndex(x => x.ReservedControllerId).IsUnique().HasFilter("[ReservedControllerId] IS NOT NULL");
    }
}

internal sealed class PendingEntryRequestConfiguration : IEntityTypeConfiguration<PendingEntryRequest>
{
    public void Configure(EntityTypeBuilder<PendingEntryRequest> builder)
    {
        builder.ToTable("PendingEntryRequests", table =>
        {
            table.HasCheckConstraint("CK_PendingEntryRequests_Source",
                "([ClientRequestId] IS NOT NULL AND [Fingerprint] IS NOT NULL AND [HardwareEventId] IS NULL) OR " +
                "([ClientRequestId] IS NULL AND [Fingerprint] IS NULL AND [HardwareEventId] IS NOT NULL)");
            table.HasCheckConstraint("CK_PendingEntryRequests_State",
                "[ControllerId] BETWEEN 1 AND 65535 AND [Status] BETWEEN 0 AND 4 AND " +
                "(([Status] = 0 AND [CurrentOperationId] IS NULL) OR ([Status] <> 0 AND [CurrentOperationId] IS NOT NULL)) AND " +
                "(([Status] IN (1, 2) AND [ResourcesReserved] = 1) OR ([Status] NOT IN (1, 2) AND [ResourcesReserved] = 0)) AND " +
                "(([Status] = 4 AND [CompletedAtUtc] IS NOT NULL) OR ([Status] <> 4 AND [CompletedAtUtc] IS NULL))");
            table.HasCheckConstraint("CK_PendingEntryRequests_Payment", "[BaseAmount] >= 0 AND " +
                "([BaseAmount] = 0 OR [PaymentConfirmedAtUtc] IS NOT NULL) AND " +
                "(([SettledBy] IS NULL AND [SettledAt] IS NULL) OR " +
                "([SettledBy] IS NOT NULL AND [SettledAt] IS NOT NULL AND [PaymentConfirmedAtUtc] IS NOT NULL AND [BaseAmount] > 0))");
        });
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.RowVersion).IsRowVersion();
        builder.Property(x => x.UniqueGuidPart).HasColumnType("binary(4)");
        builder.Property(x => x.Fingerprint).HasMaxLength(64).IsUnicode(false);
        builder.Property(x => x.BaseAmount).HasPrecision(18, 2);
        builder.Property(x => x.SubscriberNationalId).HasMaxLength(450);
        builder.Property(x => x.SubscriberVehicleKey).HasMaxLength(450);
        builder.Property(x => x.CardReservationKey).HasMaxLength(450);
        builder.HasIndex(x => x.TicketId).IsUnique();
        builder.HasIndex(x => x.UniqueGuidPart).IsUnique();
        builder.HasIndex(x => x.ClientRequestId).IsUnique();
        builder.HasIndex(x => x.HardwareEventId).IsUnique();
        builder.HasIndex(x => new { x.GateId, x.PaymentConfirmedAtUtc });
        builder.HasIndex(x => new { x.UserId, x.PaymentConfirmedAtUtc });
        // Keep normalized legacy plate checks off the full issued-request history.
        builder.HasIndex(x => x.Status).HasFilter("[Status] <> 4 AND [ResourcesReserved] = 0 AND [BaseAmount] > 0")
            .IncludeProperties(x => new { x.VehicleNumber, x.PaymentConfirmedAtUtc, x.GateId, x.UserId });
        builder.HasIndex(x => x.SubscriberId).IsUnique().HasFilter("[ResourcesReserved] = 1 AND [SubscriberId] IS NOT NULL");
        builder.HasIndex(x => x.SubscriberNationalId).IsUnique()
            .HasFilter("[ResourcesReserved] = 1 AND [SubscriberNationalId] IS NOT NULL AND [SubscriberNationalId] <> N''");
        builder.HasIndex(x => x.SubscriberVehicleKey).IsUnique().HasFilter("[ResourcesReserved] = 1 AND [SubscriberVehicleKey] IS NOT NULL");
        builder.HasIndex(x => x.CardReservationKey).IsUnique().HasFilter("[ResourcesReserved] = 1 AND [CardReservationKey] IS NOT NULL");
        builder.HasIndex(x => x.LprCaptureId).IsUnique().HasFilter("[ResourcesReserved] = 1 AND [LprCaptureId] IS NOT NULL");
        builder.HasOne<ParkingGate>().WithMany().HasForeignKey(x => x.GateId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.SettledBy).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ParkingHardwareEvent>().WithMany().HasForeignKey(x => x.HardwareEventId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class PendingEntryAttachmentConfiguration : IEntityTypeConfiguration<PendingEntryAttachment>
{
    public void Configure(EntityTypeBuilder<PendingEntryAttachment> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.Path).HasMaxLength(450);
        builder.HasIndex(x => x.Path).IsUnique();
        builder.HasOne<PendingEntryRequest>().WithMany().HasForeignKey(x => x.EntryRequestId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class OvernightPenaltyCoverageConfiguration : IEntityTypeConfiguration<OvernightPenaltyCoverage>
{
    public void Configure(EntityTypeBuilder<OvernightPenaltyCoverage> builder)
    {
        builder.ToTable("OvernightPenaltyCoverages");
        builder.HasKey(x => new { x.TicketIdSnapshot, x.BusinessDate });
        builder.HasOne<TicketExceedTransaction>().WithMany().HasForeignKey(x => x.PaymentId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed record TransactionReceipt(Guid Id);

internal sealed class TransactionReceiptConfiguration : IEntityTypeConfiguration<TransactionReceipt>
{
    public void Configure(EntityTypeBuilder<TransactionReceipt> builder)
    {
        builder.ToTable("TransactionReceipts");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
    }
}
