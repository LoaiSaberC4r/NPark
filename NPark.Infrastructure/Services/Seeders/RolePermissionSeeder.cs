using BuildingBlock.Application.Repositories;
using Microsoft.Extensions.Logging;
using NPark.Application.Abstraction;
using NPark.Domain.Entities;

namespace NPark.Infrastructure.Services.Seeders
{
    internal class RolePermissionSeeder : ISeeder
    {
        public int ExecutionOrder { get; set; } = 3;
        private readonly IGenericRepository<RolePermission> _rolePermissionRepo;
        private readonly ILogger<RolePermissionSeeder> _logger;

        public RolePermissionSeeder(
            IGenericRepository<RolePermission> rolePermissionRepo,
            ILogger<RolePermissionSeeder> logger)
        {
            _rolePermissionRepo = rolePermissionRepo ?? throw new ArgumentNullException(nameof(rolePermissionRepo));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        public async Task SeedAsync(CancellationToken cancellationToken = default)
        {
            var toInsert = new List<RolePermission>();

            async Task AddIfNotExists(Guid roleId, Guid permissionId)
            {
                var exists = await _rolePermissionRepo.IsExistAsync(
                    rp => rp.RoleId == roleId && rp.PermissionId == permissionId,
                    cancellationToken);

                if (exists)
                {
                    _logger.LogInformation(
                        "RolePermission already exists for Role {RoleId} and Permission {PermissionId}. Skipping.",
                        roleId, permissionId);
                    return;
                }

                toInsert.Add(RolePermission.Create(roleId, permissionId));
            }

            // Admin → كل الـ Permissions
            await AddIfNotExists(RoleSeeder.AdminRoleId, PermissionSeeder.CreatePermissionId);
            await AddIfNotExists(RoleSeeder.AdminRoleId, PermissionSeeder.ReadPermissionId);
            await AddIfNotExists(RoleSeeder.AdminRoleId, PermissionSeeder.UpdatePermissionId);
            await AddIfNotExists(RoleSeeder.AdminRoleId, PermissionSeeder.DeletePermissionId);
            await AddIfNotExists(RoleSeeder.AdminRoleId, PermissionSeeder.GenerateTicketPermissionId);
            await AddIfNotExists(RoleSeeder.AdminRoleId, PermissionSeeder.GetTicketsPermissionId);

            foreach (var role in new[] { RoleSeeder.AdminRoleId, RoleSeeder.EntranceCashierRoleId })
            {
                await AddIfNotExists(role, PermissionSeeder.CreateMembershipsId);
                await AddIfNotExists(role, PermissionSeeder.ReadMembershipsId);
                await AddIfNotExists(role, PermissionSeeder.UpdateMembershipsId);
                await AddIfNotExists(role, PermissionSeeder.RenewMembershipsId);
                await AddIfNotExists(role, PermissionSeeder.ReadMembershipHistoryId);
            }

            await AddIfNotExists(RoleSeeder.EntranceCashierRoleId, PermissionSeeder.GenerateTicketPermissionId);
            await AddIfNotExists(RoleSeeder.EntranceCashierRoleId, PermissionSeeder.GetTicketsPermissionId);

            // ExitCashier → GetTickets فقط
            await AddIfNotExists(RoleSeeder.ExitCashierRoleId, PermissionSeeder.GetTicketsPermissionId);
            //Supervisor → collectTickets
            await AddIfNotExists(RoleSeeder.SupervisorRoleId, PermissionSeeder.CollectTicketsPermissionId);
            await AddIfNotExists(RoleSeeder.SupervisorRoleId, PermissionSeeder.GetTicketsPermissionId);

            await AddIfNotExists(RoleSeeder.AdminRoleId, PermissionSeeder.ViewMembershipFinanceId);
            await AddIfNotExists(RoleSeeder.SupervisorRoleId, PermissionSeeder.SettleMembershipsId);

            if (toInsert.Count == 0)
            {
                _logger.LogInformation("All RolePermission mappings already exist. Skipping RolePermissionSeeder.");
                return;
            }

            await _rolePermissionRepo.AddRangeAsync(toInsert, cancellationToken);
            await _rolePermissionRepo.SaveChangesAsync(cancellationToken);

            _logger.LogInformation("RolePermission Seeded Successfully.");
        }
    }
}