using BuildingBlock.Application.Repositories;
using Microsoft.Extensions.Logging;
using NPark.Application.Abstraction;
using NPark.Domain.Entities;

namespace NPark.Infrastructure.Services.Seeders
{
    internal class PermissionSeeder : ISeeder
    {
        public int ExecutionOrder { get; set; } = 1;
        private readonly IGenericRepository<Permission> _permissionRepo;
        private readonly ILogger<PermissionSeeder> _logger;

        // CRUD Permissions القديمة
        public static readonly Guid CreatePermissionId = new("d6f0b8ae-7b3f-4a32-9f38-306eec4c80ff");

        public static readonly Guid ReadPermissionId = new("c4f8b057-b37f-4570-bc65-d29d830fb89d");
        public static readonly Guid UpdatePermissionId = new("17a145f1-ef9d-4f74-98ff-bab12c997b8b");
        public static readonly Guid DeletePermissionId = new("42a3a074-d2c4-459d-bec9-cd6e29b7b38f");
        public static readonly Guid CollectTicketsPermissionId = new("55555555-5555-5555-5555-555555555555");

        public static readonly Guid CreateMembershipsId = new("ccc7bcfe-4967-4f64-b4b7-327512c03264");
        public static readonly Guid ReadMembershipsId = new("a17d98b0-c358-4e60-9038-e9768ba3246a");
        public static readonly Guid UpdateMembershipsId = new("2351c737-6185-40c7-895d-889586fcca3e");
        public static readonly Guid RenewMembershipsId = new("423cf78c-c539-40f2-b9ff-f17eb6a9ff22");
        public static readonly Guid ReadMembershipHistoryId = new("43d70859-c011-43aa-862b-46d558a9ee02");
        public static readonly Guid SettleMembershipsId = new("5d3c7ca1-94c0-42e9-ae3a-e69916bc4296");
        public static readonly Guid ViewMembershipFinanceId = new("8bac382a-f375-4e90-a299-efec933aa268");

        // Parking domain Permissions الجديدة
        public static readonly Guid GenerateTicketPermissionId = new("33333333-3333-3333-3333-333333333333");

        public static readonly Guid GetTicketsPermissionId = new("44444444-4444-4444-4444-444444444444");

        public PermissionSeeder(IGenericRepository<Permission> permissionRepo, ILogger<PermissionSeeder> logger)
        {
            _permissionRepo = permissionRepo ?? throw new ArgumentNullException(nameof(permissionRepo));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        public async Task SeedAsync(CancellationToken cancellationToken = default)
        {
            var toInsert = new List<Permission>();

            async Task AddIfNotExists(Guid id, string name, string nameAr, string desc)
            {
                var existing = await _permissionRepo.GetByIdAsync(id, cancellationToken);
                if (existing is not null)
                {
                    _logger.LogInformation("Permission {PermissionName} already exists. Skipping.", name);
                    return;
                }

                toInsert.Add(Permission.CreateWithID(id, name, nameAr, desc));
            }

            // CRUD
            await AddIfNotExists(CreatePermissionId, "Create", "إضافة", "For Creating");
            await AddIfNotExists(ReadPermissionId, "Read", "قراءة", "For Reading");
            await AddIfNotExists(UpdatePermissionId, "Update", "تعديل", "For Updating");
            await AddIfNotExists(DeletePermissionId, "Delete", "حذف", "For Deleting");

            // Parking domain
            await AddIfNotExists(GenerateTicketPermissionId, "GenerateTicket", "توليد تذكرة", "Generate parking ticket at entrance");
            await AddIfNotExists(GetTicketsPermissionId, "GetTickets", "عرض التذاكر", "Retrieve parking tickets");
            // Add CollectTickets Permission
            await AddIfNotExists(CollectTicketsPermissionId, "CollectTickets", "جمع التذاكر", "Permission to collect tickets from the system");
            await AddIfNotExists(CreateMembershipsId, "CreateMemberships", "إضافة الاشتراكات", "Create memberships");
            await AddIfNotExists(ReadMembershipsId, "ReadMemberships", "عرض الاشتراكات", "Read membership profiles");
            await AddIfNotExists(UpdateMembershipsId, "UpdateMemberships", "تعديل الاشتراكات", "Edit membership profiles");
            await AddIfNotExists(RenewMembershipsId, "RenewMemberships", "تجديد الاشتراكات", "Confirm membership renewals");
            await AddIfNotExists(ReadMembershipHistoryId, "ReadMembershipHistory", "سجل الاشتراكات", "View membership history");
            await AddIfNotExists(SettleMembershipsId, "SettleMemberships", "تسوية الاشتراكات", "Settle membership payments within the current scope");
            await AddIfNotExists(ViewMembershipFinanceId, "ViewMembershipFinance", "تقارير الاشتراكات", "View system-wide membership financial reports");
            if (toInsert.Count == 0)
            {
                _logger.LogInformation("All permissions already exist. Skipping PermissionSeeder.");
                return;
            }

            await _permissionRepo.AddRangeAsync(toInsert, cancellationToken);
            await _permissionRepo.SaveChangesAsync(cancellationToken);

            _logger.LogInformation("Permissions Seeded Successfully.");
        }
    }
}