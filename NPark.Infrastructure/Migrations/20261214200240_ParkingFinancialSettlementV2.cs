using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NPark.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ParkingFinancialSettlementV2 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "ExpectedValidExitDate",
                table: "TicketExceedTransactions",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "PaymentConfirmedAtUtc",
                table: "TicketCollectionTransactionTickets",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PricingModeSnapshot",
                table: "TicketCollectionTransactionTickets",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RequestFingerprint",
                table: "TicketCollectionTransactions",
                type: "varchar(64)",
                unicode: false,
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "RequestId",
                table: "TicketCollectionTransactions",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "SettledAtUtc",
                table: "TicketCollectionTransactions",
                type: "datetime2",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_TicketCollectionTransactions_GateId_CollectedBy_CollectedAt",
                table: "TicketCollectionTransactions",
                columns: new[] { "GateId", "CollectedBy", "CollectedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_TicketCollectionTransactions_RequestId",
                table: "TicketCollectionTransactions",
                column: "RequestId",
                unique: true,
                filter: "[RequestId] IS NOT NULL");

            foreach (var table in new[] { "TicketCollectionTransactions", "TicketCollectionTransactionLines", "TicketCollectionTransactionTickets" })
                migrationBuilder.Sql($"""
                    EXEC(N'CREATE TRIGGER [dbo].[TR_{table}_Immutable] ON [dbo].[{table}]
                    AFTER UPDATE, DELETE AS
                    BEGIN
                        IF EXISTS (SELECT 1 FROM deleted)
                            THROW 51002, ''Parking settlement history is immutable.'', 1;
                    END');
                    """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM dbo.TicketCollectionTransactions WHERE RequestId IS NOT NULL)
                    OR EXISTS (SELECT 1 FROM dbo.TicketExceedTransactions WHERE ExpectedValidExitDate IS NOT NULL)
                    OR EXISTS (SELECT 1 FROM dbo.TicketCollectionTransactionTickets WHERE PaymentConfirmedAtUtc IS NOT NULL OR PricingModeSnapshot IS NOT NULL)
                    THROW 51003, 'Financial snapshots exist. Roll forward to preserve history.', 1;
                """);
            foreach (var table in new[] { "TicketCollectionTransactions", "TicketCollectionTransactionLines", "TicketCollectionTransactionTickets" })
                migrationBuilder.Sql($"DROP TRIGGER [dbo].[TR_{table}_Immutable]");

            migrationBuilder.DropIndex(
                name: "IX_TicketCollectionTransactions_GateId_CollectedBy_CollectedAt",
                table: "TicketCollectionTransactions");

            migrationBuilder.DropIndex(
                name: "IX_TicketCollectionTransactions_RequestId",
                table: "TicketCollectionTransactions");

            migrationBuilder.DropColumn(
                name: "ExpectedValidExitDate",
                table: "TicketExceedTransactions");

            migrationBuilder.DropColumn(
                name: "PaymentConfirmedAtUtc",
                table: "TicketCollectionTransactionTickets");

            migrationBuilder.DropColumn(
                name: "PricingModeSnapshot",
                table: "TicketCollectionTransactionTickets");

            migrationBuilder.DropColumn(
                name: "RequestFingerprint",
                table: "TicketCollectionTransactions");

            migrationBuilder.DropColumn(
                name: "RequestId",
                table: "TicketCollectionTransactions");

            migrationBuilder.DropColumn(
                name: "SettledAtUtc",
                table: "TicketCollectionTransactions");
        }
    }
}
