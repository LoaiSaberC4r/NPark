using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NPark.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddDispenserV2TicketIdentity : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<byte[]>(
                name: "RawPayload",
                table: "ParkingHardwareEvents",
                type: "varbinary(34)",
                maxLength: 34,
                nullable: false,
                oldClrType: typeof(byte[]),
                oldType: "varbinary(31)",
                oldMaxLength: 31);

            migrationBuilder.CreateTable(
                name: "DispenserV2TicketIdentity",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TicketId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ParkingSystemConfigurationId = table.Column<int>(type: "int", nullable: false),
                    GateId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ControllerId = table.Column<int>(type: "int", nullable: false),
                    HardwareGateId = table.Column<byte>(type: "tinyint", nullable: false),
                    TicketSequence = table.Column<long>(type: "bigint", nullable: false),
                    OriginalQrBytes = table.Column<byte[]>(type: "binary(13)", nullable: false),
                    EntryUtc = table.Column<DateTime>(type: "datetime2(0)", precision: 0, nullable: false),
                    ReceivedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    HardwareEventId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DispenserV2TicketIdentity", x => x.Id)
                        .Annotation("SqlServer:Clustered", true);
                    table.CheckConstraint("CK_DispenserV2_Controller", "[ControllerId] BETWEEN 1 AND 65535");
                    table.CheckConstraint("CK_DispenserV2_Gate", "[HardwareGateId] BETWEEN 1 AND 255");
                    table.CheckConstraint("CK_DispenserV2_Parking", "[ParkingSystemConfigurationId] > 0");
                    table.CheckConstraint("CK_DispenserV2_Sequence", "[TicketSequence] BETWEEN 1 AND 4294967295");
                });

            migrationBuilder.CreateIndex(
                name: "IX_DispenserV2TicketIdentity_ControllerId_GateId_ParkingSystemConfigurationId_HardwareGateId",
                table: "DispenserV2TicketIdentity",
                columns: new[] { "ControllerId", "GateId", "ParkingSystemConfigurationId", "HardwareGateId" });

            migrationBuilder.CreateIndex(
                name: "IX_DispenserV2TicketIdentity_HardwareEventId",
                table: "DispenserV2TicketIdentity",
                column: "HardwareEventId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DispenserV2TicketIdentity_ParkingSystemConfigurationId_ControllerId_HardwareGateId_TicketSequence",
                table: "DispenserV2TicketIdentity",
                columns: new[] { "ParkingSystemConfigurationId", "ControllerId", "HardwareGateId", "TicketSequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DispenserV2TicketIdentity_ParkingSystemConfigurationId_OriginalQrBytes",
                table: "DispenserV2TicketIdentity",
                columns: new[] { "ParkingSystemConfigurationId", "OriginalQrBytes" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DispenserV2TicketIdentity_TicketId",
                table: "DispenserV2TicketIdentity",
                column: "TicketId",
                unique: true);

            migrationBuilder.Sql("""
                EXEC(N'CREATE TRIGGER dbo.TR_DispenserV2TicketIdentity_Immutable ON dbo.DispenserV2TicketIdentity
                AFTER UPDATE, DELETE AS
                BEGIN
                    SET NOCOUNT ON;
                    IF EXISTS (SELECT 1 FROM deleted)
                        THROW 51208, ''A dispenser ticket identity is immutable.'', 1;
                END')
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM dbo.DispenserV2TicketIdentity)
                    OR EXISTS (SELECT 1 FROM dbo.ParkingHardwareEvents WHERE DATALENGTH(RawPayload) > 31)
                    THROW 51209, 'Preserve dispenser tickets and events. Deploy a compatible forward fix.', 1;
                """);
            migrationBuilder.DropTable(
                name: "DispenserV2TicketIdentity");

            migrationBuilder.AlterColumn<byte[]>(
                name: "RawPayload",
                table: "ParkingHardwareEvents",
                type: "varbinary(31)",
                maxLength: 31,
                nullable: false,
                oldClrType: typeof(byte[]),
                oldType: "varbinary(34)",
                oldMaxLength: 34);
        }
    }
}
