using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NPark.Domain.Entities;

namespace NPark.Infrastructure.Configuration;

internal sealed class DispenserV2TicketIdentityConfiguration : IEntityTypeConfiguration<DispenserV2TicketIdentity>
{
    public void Configure(EntityTypeBuilder<DispenserV2TicketIdentity> builder)
    {
        builder.ToTable("DispenserV2TicketIdentity", table =>
        {
            table.HasCheckConstraint("CK_DispenserV2_Controller", "[ControllerId] BETWEEN 1 AND 65535");
            table.HasCheckConstraint("CK_DispenserV2_Gate", "[HardwareGateId] BETWEEN 1 AND 255");
            table.HasCheckConstraint("CK_DispenserV2_Sequence", "[TicketSequence] BETWEEN 1 AND 4294967295");
            table.HasCheckConstraint("CK_DispenserV2_Parking", "[ParkingSystemConfigurationId] > 0");
        });
        builder.HasKey(x => x.Id).IsClustered();
        builder.Property(x => x.Id).UseIdentityColumn();
        builder.Property(x => x.OriginalQrBytes).HasField("_originalQrBytes").HasColumnType("binary(13)").IsRequired();
        builder.Property(x => x.EntryUtc).HasPrecision(0);
        builder.Property(x => x.ReceivedAtUtc).HasPrecision(3);
        builder.HasIndex(x => x.TicketId).IsUnique();
        builder.HasIndex(x => new { x.ParkingSystemConfigurationId, x.ControllerId, x.HardwareGateId, x.TicketSequence }).IsUnique();
        builder.HasIndex(x => new { x.ParkingSystemConfigurationId, x.OriginalQrBytes }).IsUnique();
        builder.HasIndex(x => x.HardwareEventId).IsUnique();
        // Detect historical lane changes even after the controller moved to a different parking.
        builder.HasIndex(x => new { x.ControllerId, x.GateId, x.ParkingSystemConfigurationId, x.HardwareGateId });
    }
}
