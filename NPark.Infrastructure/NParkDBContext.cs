using BuildingBlock.Infrastracture.Extensions;
using Microsoft.EntityFrameworkCore;
using NPark.Domain.Entities;
using NPark.Infrastructure.Configuration;

namespace NPark.Infrastructure
{
    public class NParkDBContext : DbContext
    {
        public NParkDBContext(DbContextOptions<NParkDBContext> options)
: base(options) { }

        public DbSet<DispenserV2TicketIdentity> DispenserV2TicketIdentities => Set<DispenserV2TicketIdentity>();
        public DbSet<LprCapture> LprCaptures => Set<LprCapture>();
        public DbSet<LprCaptureArchive> LprCapturesArchive => Set<LprCaptureArchive>();
        public DbSet<ParkingHardwareEvent> ParkingHardwareEvents => Set<ParkingHardwareEvent>();
        public DbSet<PendingEntryRequest> PendingEntryRequests => Set<PendingEntryRequest>();
        public DbSet<PendingEntryAttachment> PendingEntryAttachments => Set<PendingEntryAttachment>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.HasSequence<long>("GateCommandIds").StartsAt(1).HasMin(1).HasMax(long.MaxValue);
            modelBuilder.MapVehicleNumberComparison();
            modelBuilder.ApplySoftDeleteQueryFilter();
            modelBuilder.ApplyConfigurationsFromAssembly(typeof(NParkDBContext).Assembly);
        }
    }
}
