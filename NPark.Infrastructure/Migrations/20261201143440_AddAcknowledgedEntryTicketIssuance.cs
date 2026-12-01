using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NPark.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddAcknowledgedEntryTicketIssuance : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "EntryAttemptKey",
                table: "GateOperations",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "EntryRequestId",
                table: "GateOperations",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "PendingEntryRequests",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TicketId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UniqueGuidPart = table.Column<byte[]>(type: "binary(4)", nullable: false),
                    ClientRequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Fingerprint = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true),
                    GateId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ControllerId = table.Column<int>(type: "int", nullable: false),
                    PricingMode = table.Column<int>(type: "int", nullable: false),
                    PricingSchemeId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    BaseAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    PaymentConfirmedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    SettledBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    SettledAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    SubscriberId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    SubscriberNationalId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    SubscriberVehicleKey = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    VehicleNumber = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CardNumber = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CardReservationKey = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    StartDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CompletedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    Status = table.Column<int>(type: "int", nullable: false),
                    ResourcesReserved = table.Column<bool>(type: "bit", nullable: false),
                    CurrentOperationId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    HardwareEventId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    LprCaptureId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PendingEntryRequests", x => x.Id);
                    table.CheckConstraint("CK_PendingEntryRequests_Payment", "[BaseAmount] >= 0 AND ([BaseAmount] = 0 OR [PaymentConfirmedAtUtc] IS NOT NULL) AND (([SettledBy] IS NULL AND [SettledAt] IS NULL) OR ([SettledBy] IS NOT NULL AND [SettledAt] IS NOT NULL AND [PaymentConfirmedAtUtc] IS NOT NULL AND [BaseAmount] > 0))");
                    table.CheckConstraint("CK_PendingEntryRequests_Source", "([ClientRequestId] IS NOT NULL AND [Fingerprint] IS NOT NULL AND [HardwareEventId] IS NULL) OR ([ClientRequestId] IS NULL AND [Fingerprint] IS NULL AND [HardwareEventId] IS NOT NULL)");
                    table.CheckConstraint("CK_PendingEntryRequests_State", "[ControllerId] BETWEEN 1 AND 65535 AND [Status] BETWEEN 0 AND 4 AND (([Status] = 0 AND [CurrentOperationId] IS NULL) OR ([Status] <> 0 AND [CurrentOperationId] IS NOT NULL)) AND (([Status] IN (1, 2) AND [ResourcesReserved] = 1) OR ([Status] NOT IN (1, 2) AND [ResourcesReserved] = 0)) AND (([Status] = 4 AND [CompletedAtUtc] IS NOT NULL) OR ([Status] <> 4 AND [CompletedAtUtc] IS NULL))");
                    table.ForeignKey(
                        name: "FK_PendingEntryRequests_ParkingGate_GateId",
                        column: x => x.GateId,
                        principalTable: "ParkingGate",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PendingEntryRequests_ParkingHardwareEvents_HardwareEventId",
                        column: x => x.HardwareEventId,
                        principalTable: "ParkingHardwareEvents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PendingEntryRequests_Users_SettledBy",
                        column: x => x.SettledBy,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PendingEntryRequests_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PendingEntryAttachments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EntryRequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Path = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    IsScannerPhoto = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PendingEntryAttachments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PendingEntryAttachments_PendingEntryRequests_EntryRequestId",
                        column: x => x.EntryRequestId,
                        principalTable: "PendingEntryRequests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_GateOperations_EntryRequestId_EntryAttemptKey",
                table: "GateOperations",
                columns: new[] { "EntryRequestId", "EntryAttemptKey" },
                unique: true,
                filter: "[EntryRequestId] IS NOT NULL AND [EntryAttemptKey] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PendingEntryAttachments_EntryRequestId",
                table: "PendingEntryAttachments",
                column: "EntryRequestId");

            migrationBuilder.CreateIndex(
                name: "IX_PendingEntryAttachments_Path",
                table: "PendingEntryAttachments",
                column: "Path",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PendingEntryRequests_CardReservationKey",
                table: "PendingEntryRequests",
                column: "CardReservationKey",
                unique: true,
                filter: "[ResourcesReserved] = 1 AND [CardReservationKey] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PendingEntryRequests_ClientRequestId",
                table: "PendingEntryRequests",
                column: "ClientRequestId",
                unique: true,
                filter: "[ClientRequestId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PendingEntryRequests_GateId_PaymentConfirmedAtUtc",
                table: "PendingEntryRequests",
                columns: new[] { "GateId", "PaymentConfirmedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_PendingEntryRequests_HardwareEventId",
                table: "PendingEntryRequests",
                column: "HardwareEventId",
                unique: true,
                filter: "[HardwareEventId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PendingEntryRequests_LprCaptureId",
                table: "PendingEntryRequests",
                column: "LprCaptureId",
                unique: true,
                filter: "[ResourcesReserved] = 1 AND [LprCaptureId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PendingEntryRequests_SettledBy",
                table: "PendingEntryRequests",
                column: "SettledBy");

            migrationBuilder.CreateIndex(
                name: "IX_PendingEntryRequests_SubscriberId",
                table: "PendingEntryRequests",
                column: "SubscriberId",
                unique: true,
                filter: "[ResourcesReserved] = 1 AND [SubscriberId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PendingEntryRequests_SubscriberNationalId",
                table: "PendingEntryRequests",
                column: "SubscriberNationalId",
                unique: true,
                filter: "[ResourcesReserved] = 1 AND [SubscriberNationalId] IS NOT NULL AND [SubscriberNationalId] <> N''");

            migrationBuilder.CreateIndex(
                name: "IX_PendingEntryRequests_SubscriberVehicleKey",
                table: "PendingEntryRequests",
                column: "SubscriberVehicleKey",
                unique: true,
                filter: "[ResourcesReserved] = 1 AND [SubscriberVehicleKey] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PendingEntryRequests_TicketId",
                table: "PendingEntryRequests",
                column: "TicketId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PendingEntryRequests_UniqueGuidPart",
                table: "PendingEntryRequests",
                column: "UniqueGuidPart",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PendingEntryRequests_UserId_PaymentConfirmedAtUtc",
                table: "PendingEntryRequests",
                columns: new[] { "UserId", "PaymentConfirmedAtUtc" });

            migrationBuilder.AddForeignKey(
                name: "FK_GateOperations_PendingEntryRequests_EntryRequestId",
                table: "GateOperations",
                column: "EntryRequestId",
                principalTable: "PendingEntryRequests",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [PendingEntryRequests])
                    THROW 51000, 'Entry requests exist. Rollback would discard entry and payment history.', 1;
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_GateOperations_PendingEntryRequests_EntryRequestId",
                table: "GateOperations");

            migrationBuilder.DropTable(
                name: "PendingEntryAttachments");

            migrationBuilder.DropTable(
                name: "PendingEntryRequests");

            migrationBuilder.DropIndex(
                name: "IX_GateOperations_EntryRequestId_EntryAttemptKey",
                table: "GateOperations");

            migrationBuilder.DropColumn(
                name: "EntryAttemptKey",
                table: "GateOperations");

            migrationBuilder.DropColumn(
                name: "EntryRequestId",
                table: "GateOperations");
        }
    }
}
