using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NPark.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ExitCaptureReceipts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Source",
                table: "GateOperations",
                type: "nvarchar(24)",
                maxLength: 24,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "LprCaptureReceipts",
                columns: table => new
                {
                    CaptureId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DeviceId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ExternalId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    GateId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ParkingId = table.Column<int>(type: "int", nullable: false),
                    ControllerId = table.Column<int>(type: "int", nullable: true),
                    PlateHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    ReceivedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Mode = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    Disposition = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    ReasonCode = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    TicketId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    OperationId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    DuplicateOf = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    LastReplayAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LprCaptureReceipts", x => x.CaptureId);
                    table.ForeignKey(
                        name: "FK_LprCaptureReceipts_GateOperations_OperationId",
                        column: x => x.OperationId,
                        principalTable: "GateOperations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LprCaptureReceipts_DeviceId_ExternalId",
                table: "LprCaptureReceipts",
                columns: new[] { "DeviceId", "ExternalId" },
                unique: true,
                filter: "[ExternalId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_LprCaptureReceipts_DeviceId_GateId_PlateHash_ReceivedAtUtc",
                table: "LprCaptureReceipts",
                columns: new[] { "DeviceId", "GateId", "PlateHash", "ReceivedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_LprCaptureReceipts_OperationId",
                table: "LprCaptureReceipts",
                column: "OperationId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LprCaptureReceipts");

            migrationBuilder.DropColumn(
                name: "Source",
                table: "GateOperations");
        }
    }
}
