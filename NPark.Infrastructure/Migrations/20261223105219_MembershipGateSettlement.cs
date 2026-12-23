using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NPark.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class MembershipGateSettlement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Inspect the complete legacy table before any DDL. Do not guess at a replacement UID.
            migrationBuilder.Sql("""
                DECLARE @ws nvarchar(32) = NCHAR(9)+NCHAR(10)+NCHAR(11)+NCHAR(12)+NCHAR(13)+NCHAR(32)+NCHAR(133)+NCHAR(160)+NCHAR(5760)+NCHAR(8192)+NCHAR(8193)+NCHAR(8194)+NCHAR(8195)+NCHAR(8196)+NCHAR(8197)+NCHAR(8198)+NCHAR(8199)+NCHAR(8200)+NCHAR(8201)+NCHAR(8202)+NCHAR(8232)+NCHAR(8233)+NCHAR(8239)+NCHAR(8287)+NCHAR(12288);
                IF EXISTS (SELECT 1 FROM dbo.ParkingMemberships WITH (TABLOCKX, HOLDLOCK)
                    WHERE CardNumber IS NOT NULL AND (DATALENGTH(CardNumber) NOT BETWEEN 2 AND 200
                        OR DATALENGTH(CardNumber) <> DATALENGTH(TRIM(@ws FROM CardNumber COLLATE Latin1_General_100_BIN2))))
                    THROW 51205, 'Blank, padded or overlength membership card. Run docs/MEMBERSHIP_GATE_PREFLIGHT.sql.', 1;
                IF EXISTS (SELECT 1 FROM dbo.ParkingMemberships WHERE CardNumber IS NOT NULL
                    GROUP BY CardNumber COLLATE Latin1_General_100_CI_AS_KS_WS HAVING COUNT_BIG(*) > 1)
                    THROW 51206, 'Duplicate membership card. Run docs/MEMBERSHIP_GATE_PREFLIGHT.sql.', 1;
                """);

            migrationBuilder.AlterColumn<string>(
                name: "CardNumber",
                table: "TicketExceedTransactions",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(50)",
                oldMaxLength: 50,
                oldNullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "GateSettlementId",
                table: "TicketCollectionTransactions",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "CardNumber",
                table: "ParkingMemberships",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true,
                collation: "Latin1_General_100_CI_AS_KS_WS",
                oldClrType: typeof(string),
                oldType: "nvarchar(max)");

            migrationBuilder.AddColumn<Guid>(
                name: "GateSettlementId",
                table: "MembershipSettlements",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "GateSettlements",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequestFingerprint = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    GateId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SupervisorUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SettledAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    BusinessDate = table.Column<DateOnly>(type: "date", nullable: false),
                    TotalAmount = table.Column<decimal>(type: "decimal(21,2)", precision: 21, scale: 2, nullable: false),
                    TransactionCount = table.Column<int>(type: "int", nullable: false),
                    ReceiptJson = table.Column<string>(type: "nvarchar(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GateSettlements", x => x.Id);
                    table.CheckConstraint("CK_GateSettlements_Receipt", "[TotalAmount] > 0 AND [TransactionCount] > 0 AND ISJSON([ReceiptJson]) = 1");
                    table.ForeignKey(
                        name: "FK_GateSettlements_ParkingGate_GateId",
                        column: x => x.GateId,
                        principalTable: "ParkingGate",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_GateSettlements_Users_SupervisorUserId",
                        column: x => x.SupervisorUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TicketCollectionTransactions_GateSettlementId",
                table: "TicketCollectionTransactions",
                column: "GateSettlementId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ParkingMemberships_Card",
                table: "ParkingMemberships",
                sql: "[CardNumber] IS NULL OR (DATALENGTH([CardNumber]) > 0 AND UNICODE(LEFT([CardNumber],1)) NOT IN (9,10,11,12,13,32,133,160,5760,8192,8193,8194,8195,8196,8197,8198,8199,8200,8201,8202,8232,8233,8239,8287,12288) AND UNICODE(RIGHT([CardNumber],1)) NOT IN (9,10,11,12,13,32,133,160,5760,8192,8193,8194,8195,8196,8197,8198,8199,8200,8201,8202,8232,8233,8239,8287,12288))");

            migrationBuilder.CreateIndex(
                name: "IX_ParkingMemberships_CardNumber",
                table: "ParkingMemberships",
                column: "CardNumber",
                unique: true,
                filter: "[CardNumber] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_MembershipSettlements_GateSettlementId",
                table: "MembershipSettlements",
                column: "GateSettlementId");

            migrationBuilder.CreateIndex(
                name: "IX_GateSettlements_GateId_SupervisorUserId_SettledAtUtc",
                table: "GateSettlements",
                columns: new[] { "GateId", "SupervisorUserId", "SettledAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_GateSettlements_RequestId",
                table: "GateSettlements",
                column: "RequestId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_GateSettlements_SupervisorUserId",
                table: "GateSettlements",
                column: "SupervisorUserId");

            migrationBuilder.AddForeignKey(
                name: "FK_MembershipSettlements_GateSettlements_GateSettlementId",
                table: "MembershipSettlements",
                column: "GateSettlementId",
                principalTable: "GateSettlements",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_TicketCollectionTransactions_GateSettlements_GateSettlementId",
                table: "TicketCollectionTransactions",
                column: "GateSettlementId",
                principalTable: "GateSettlements",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.Sql("""
                EXEC(N'CREATE TRIGGER dbo.TR_GateSettlements_Immutable ON dbo.GateSettlements
                AFTER UPDATE, DELETE AS
                BEGIN
                    SET NOCOUNT ON;
                    IF EXISTS (SELECT 1 FROM deleted)
                        THROW 51207, ''A gate handover is immutable.'', 1;
                END');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM dbo.GateSettlements)
                    OR EXISTS (SELECT 1 FROM dbo.ParkingMemberships WHERE CardNumber IS NULL)
                    OR EXISTS (SELECT 1 FROM dbo.TicketExceedTransactions WHERE DATALENGTH(CardNumber) > 100)
                    THROW 51208, 'Incompatible records exist. Preserve receipts and cardless profiles. Use a forward fix.', 1;
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_MembershipSettlements_GateSettlements_GateSettlementId",
                table: "MembershipSettlements");

            migrationBuilder.DropForeignKey(
                name: "FK_TicketCollectionTransactions_GateSettlements_GateSettlementId",
                table: "TicketCollectionTransactions");

            migrationBuilder.DropTable(
                name: "GateSettlements");

            migrationBuilder.DropIndex(
                name: "IX_TicketCollectionTransactions_GateSettlementId",
                table: "TicketCollectionTransactions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ParkingMemberships_Card",
                table: "ParkingMemberships");

            migrationBuilder.DropIndex(
                name: "IX_ParkingMemberships_CardNumber",
                table: "ParkingMemberships");

            migrationBuilder.DropIndex(
                name: "IX_MembershipSettlements_GateSettlementId",
                table: "MembershipSettlements");

            migrationBuilder.DropColumn(
                name: "GateSettlementId",
                table: "TicketCollectionTransactions");

            migrationBuilder.DropColumn(
                name: "GateSettlementId",
                table: "MembershipSettlements");

            migrationBuilder.AlterColumn<string>(
                name: "CardNumber",
                table: "TicketExceedTransactions",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(100)",
                oldMaxLength: 100,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "CardNumber",
                table: "ParkingMemberships",
                type: "nvarchar(max)",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(100)",
                oldMaxLength: 100,
                oldNullable: true,
                oldCollation: "Latin1_General_100_CI_AS_KS_WS");
        }
    }
}
