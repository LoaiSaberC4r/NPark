using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NPark.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class EntryPageIntegrity : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Never choose an owner or release a gate as part of a schema upgrade.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [ParkingGate] WHERE [IsOccupied] = 1
                           GROUP BY [OccupiedBy] HAVING COUNT(*) > 1)
                    THROW 51110, 'Duplicate gate occupancy. Run ENTRY_PREFLIGHT.sql and obtain administrator review.', 1;
                IF EXISTS (SELECT 1 FROM [ParkingGate] g LEFT JOIN [Users] u ON u.[Id] = g.[OccupiedBy]
                           WHERE (g.[IsOccupied] = 1 AND u.[Id] IS NULL)
                              OR (ISNULL(g.[IsOccupied], 0) = 0 AND g.[OccupiedBy] IS NOT NULL))
                    THROW 51111, 'Inconsistent gate owner. Run ENTRY_PREFLIGHT.sql and obtain administrator review.', 1;
                """);

            migrationBuilder.AddColumn<Guid>(
                name: "OccupancyId",
                table: "ParkingGate",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "OccupancySessionId",
                table: "ParkingGate",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Tickets_BasePaymentGateId_BasePaymentConfirmedAtUtc",
                table: "Tickets",
                columns: new[] { "BasePaymentGateId", "BasePaymentConfirmedAtUtc" },
                filter: "[BasePaymentGateId] IS NOT NULL AND [Price] > 0");

            migrationBuilder.CreateIndex(
                name: "IX_TicketArchive_BasePaymentGateId_BasePaymentConfirmedAtUtc",
                table: "TicketArchive",
                columns: new[] { "BasePaymentGateId", "BasePaymentConfirmedAtUtc" },
                filter: "[BasePaymentGateId] IS NOT NULL AND [Price] > 0");

            migrationBuilder.CreateIndex(
                name: "IX_PendingEntryRequests_Status",
                table: "PendingEntryRequests",
                column: "Status",
                filter: "[Status] <> 4 AND [ResourcesReserved] = 0 AND [BaseAmount] > 0")
                .Annotation("SqlServer:Include", new[] { "VehicleNumber", "PaymentConfirmedAtUtc", "GateId", "UserId" });

            migrationBuilder.CreateIndex(
                name: "IX_ParkingGate_OccupiedBy",
                table: "ParkingGate",
                column: "OccupiedBy",
                unique: true,
                filter: "[IsOccupied] = 1 AND [OccupiedBy] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Tickets_BasePaymentGateId_BasePaymentConfirmedAtUtc",
                table: "Tickets");

            migrationBuilder.DropIndex(
                name: "IX_TicketArchive_BasePaymentGateId_BasePaymentConfirmedAtUtc",
                table: "TicketArchive");

            migrationBuilder.DropIndex(
                name: "IX_PendingEntryRequests_Status",
                table: "PendingEntryRequests");

            migrationBuilder.DropIndex(
                name: "IX_ParkingGate_OccupiedBy",
                table: "ParkingGate");

            migrationBuilder.DropColumn(
                name: "OccupancyId",
                table: "ParkingGate");

            migrationBuilder.DropColumn(
                name: "OccupancySessionId",
                table: "ParkingGate");
        }
    }
}
