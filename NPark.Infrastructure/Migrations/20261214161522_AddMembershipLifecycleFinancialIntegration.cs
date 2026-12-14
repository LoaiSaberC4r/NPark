using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NPark.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddMembershipLifecycleFinancialIntegration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MembershipHistory",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    MembershipId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    MemberName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Action = table.Column<int>(type: "int", nullable: false),
                    RequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Fingerprint = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    PreviousPricingSchemeId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    PreviousPricingSchemeName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    PricingSchemeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PricingSchemeName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    PricingSchemePrice = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    DurationType = table.Column<int>(type: "int", nullable: false),
                    DurationValue = table.Column<int>(type: "int", nullable: false),
                    StartTime = table.Column<TimeSpan>(type: "time", nullable: true),
                    EndTime = table.Column<TimeSpan>(type: "time", nullable: true),
                    PreviousEndDate = table.Column<DateTime>(type: "datetime2", nullable: true),
                    PeriodStartDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    NewEndDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    PerformedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PerformedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    PerformedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    BusinessDate = table.Column<DateOnly>(type: "date", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MembershipHistory", x => x.Id);
                    table.CheckConstraint("CK_MembershipHistory_Period", "[NewEndDate] > [PeriodStartDate] AND [PricingSchemePrice] >= 0 AND [DurationValue] > 0 AND [DurationType] IN (1,2,3) AND (([Action] = 1 AND [PreviousEndDate] IS NULL AND [PreviousPricingSchemeId] IS NULL) OR ([Action] = 2 AND [PreviousEndDate] IS NOT NULL AND [PreviousPricingSchemeId] IS NOT NULL AND [PeriodStartDate] >= [PreviousEndDate]))");
                    table.ForeignKey(
                        name: "FK_MembershipHistory_ParkingMemberships_MembershipId",
                        column: x => x.MembershipId,
                        principalTable: "ParkingMemberships",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MembershipHistory_PricingSchemes_PreviousPricingSchemeId",
                        column: x => x.PreviousPricingSchemeId,
                        principalTable: "PricingSchemes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MembershipHistory_PricingSchemes_PricingSchemeId",
                        column: x => x.PricingSchemeId,
                        principalTable: "PricingSchemes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MembershipHistory_Users_PerformedByUserId",
                        column: x => x.PerformedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MembershipSettlements",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Fingerprint = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    SupervisorUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SupervisorName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    EmployeeUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    GateId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    TotalAmount = table.Column<decimal>(type: "decimal(21,2)", precision: 21, scale: 2, nullable: false),
                    TransactionCount = table.Column<int>(type: "int", nullable: false),
                    SettledAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    BusinessDate = table.Column<DateOnly>(type: "date", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MembershipSettlements", x => x.Id);
                    table.CheckConstraint("CK_MembershipSettlements_Total", "[TotalAmount] > 0 AND [TransactionCount] > 0");
                    table.ForeignKey(
                        name: "FK_MembershipSettlements_ParkingGate_GateId",
                        column: x => x.GateId,
                        principalTable: "ParkingGate",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MembershipSettlements_Users_EmployeeUserId",
                        column: x => x.EmployeeUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MembershipSettlements_Users_SupervisorUserId",
                        column: x => x.SupervisorUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MembershipTransactions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    MembershipHistoryId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    MembershipId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TransactionType = table.Column<int>(type: "int", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    ReceivedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    GateId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    PaymentConfirmedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    BusinessDate = table.Column<DateOnly>(type: "date", nullable: false),
                    SettlementId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    SettledAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MembershipTransactions", x => x.Id);
                    table.CheckConstraint("CK_MembershipTransactions_Payment", "[Amount] > 0 AND [TransactionType] IN (1,2) AND (([SettlementId] IS NULL AND [SettledAtUtc] IS NULL) OR ([SettlementId] IS NOT NULL AND [SettledAtUtc] IS NOT NULL))");
                    table.ForeignKey(
                        name: "FK_MembershipTransactions_MembershipHistory_MembershipHistoryId",
                        column: x => x.MembershipHistoryId,
                        principalTable: "MembershipHistory",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MembershipTransactions_MembershipSettlements_SettlementId",
                        column: x => x.SettlementId,
                        principalTable: "MembershipSettlements",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MembershipTransactions_ParkingGate_GateId",
                        column: x => x.GateId,
                        principalTable: "ParkingGate",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MembershipTransactions_ParkingMemberships_MembershipId",
                        column: x => x.MembershipId,
                        principalTable: "ParkingMemberships",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MembershipTransactions_Users_ReceivedByUserId",
                        column: x => x.ReceivedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MembershipHistory_BusinessDate_PerformedAtUtc",
                table: "MembershipHistory",
                columns: new[] { "BusinessDate", "PerformedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_MembershipHistory_MembershipId",
                table: "MembershipHistory",
                column: "MembershipId",
                unique: true,
                filter: "[Action] = 1");

            migrationBuilder.CreateIndex(
                name: "IX_MembershipHistory_MembershipId_PerformedAtUtc",
                table: "MembershipHistory",
                columns: new[] { "MembershipId", "PerformedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_MembershipHistory_PerformedByUserId",
                table: "MembershipHistory",
                column: "PerformedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_MembershipHistory_PreviousPricingSchemeId",
                table: "MembershipHistory",
                column: "PreviousPricingSchemeId");

            migrationBuilder.CreateIndex(
                name: "IX_MembershipHistory_PricingSchemeId",
                table: "MembershipHistory",
                column: "PricingSchemeId");

            migrationBuilder.CreateIndex(
                name: "IX_MembershipHistory_RequestId",
                table: "MembershipHistory",
                column: "RequestId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MembershipSettlements_BusinessDate",
                table: "MembershipSettlements",
                column: "BusinessDate");

            migrationBuilder.CreateIndex(
                name: "IX_MembershipSettlements_EmployeeUserId_SettledAtUtc",
                table: "MembershipSettlements",
                columns: new[] { "EmployeeUserId", "SettledAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_MembershipSettlements_GateId_BusinessDate",
                table: "MembershipSettlements",
                columns: new[] { "GateId", "BusinessDate" });

            migrationBuilder.CreateIndex(
                name: "IX_MembershipSettlements_RequestId",
                table: "MembershipSettlements",
                column: "RequestId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MembershipSettlements_SupervisorUserId_SettledAtUtc",
                table: "MembershipSettlements",
                columns: new[] { "SupervisorUserId", "SettledAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_MembershipTransactions_BusinessDate_TransactionType",
                table: "MembershipTransactions",
                columns: new[] { "BusinessDate", "TransactionType" });

            migrationBuilder.CreateIndex(
                name: "IX_MembershipTransactions_GateId_SettlementId_BusinessDate",
                table: "MembershipTransactions",
                columns: new[] { "GateId", "SettlementId", "BusinessDate" });

            migrationBuilder.CreateIndex(
                name: "IX_MembershipTransactions_MembershipHistoryId",
                table: "MembershipTransactions",
                column: "MembershipHistoryId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MembershipTransactions_MembershipId",
                table: "MembershipTransactions",
                column: "MembershipId");

            migrationBuilder.CreateIndex(
                name: "IX_MembershipTransactions_PaymentConfirmedAtUtc",
                table: "MembershipTransactions",
                column: "PaymentConfirmedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_MembershipTransactions_ReceivedByUserId_SettlementId_BusinessDate",
                table: "MembershipTransactions",
                columns: new[] { "ReceivedByUserId", "SettlementId", "BusinessDate" });

            migrationBuilder.CreateIndex(
                name: "IX_MembershipTransactions_RequestId",
                table: "MembershipTransactions",
                column: "RequestId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MembershipTransactions_SettlementId",
                table: "MembershipTransactions",
                column: "SettlementId");

            // Dynamic batches keep CREATE TRIGGER valid inside EF's idempotent migration guards.
            foreach (var table in new[] { "MembershipHistory", "MembershipSettlements" })
            {
                migrationBuilder.Sql($"""
                    EXEC(N'CREATE TRIGGER [dbo].[TR_{table}_Immutable] ON [dbo].[{table}]
                    AFTER UPDATE, DELETE AS
                    BEGIN
                        SET NOCOUNT ON;
                        IF EXISTS (SELECT 1 FROM deleted)
                            THROW 51161, ''Membership records are immutable.'', 1;
                    END');
                    """);
            }
            migrationBuilder.Sql("""
                EXEC(N'CREATE TRIGGER [dbo].[TR_MembershipTransactions_Protect] ON [dbo].[MembershipTransactions]
                AFTER INSERT, UPDATE, DELETE AS
                BEGIN
                    SET NOCOUNT ON;
                    IF EXISTS (
                        SELECT 1 FROM deleted d LEFT JOIN inserted i ON i.Id = d.Id
                        LEFT JOIN dbo.MembershipSettlements s ON s.Id = i.SettlementId
                        WHERE i.Id IS NULL OR d.SettlementId IS NOT NULL OR i.SettlementId IS NULL
                           OR i.ReceivedByUserId <> s.EmployeeUserId OR i.SettledAtUtc <> s.SettledAtUtc
                           OR EXISTS (SELECT i.GateId EXCEPT SELECT s.GateId)
                           OR EXISTS (SELECT i.MembershipHistoryId, i.MembershipId, i.RequestId, i.TransactionType,
                                             i.Amount, i.ReceivedByUserId, i.GateId, i.PaymentConfirmedAtUtc, i.BusinessDate
                                      EXCEPT
                                      SELECT d.MembershipHistoryId, d.MembershipId, d.RequestId, d.TransactionType,
                                             d.Amount, d.ReceivedByUserId, d.GateId, d.PaymentConfirmedAtUtc, d.BusinessDate))
                        THROW 51162, ''Only first settlement of an intact payment is allowed.'', 1;
                    IF EXISTS (
                        SELECT 1 FROM inserted i JOIN dbo.MembershipHistory h ON h.Id = i.MembershipHistoryId
                        LEFT JOIN deleted d ON d.Id = i.Id
                        WHERE d.Id IS NULL AND (i.SettlementId IS NOT NULL OR i.MembershipId <> h.MembershipId
                            OR i.RequestId <> h.RequestId OR i.TransactionType <> h.[Action] OR i.Amount <> h.PricingSchemePrice
                            OR i.ReceivedByUserId <> h.PerformedByUserId OR i.PaymentConfirmedAtUtc <> h.PerformedAtUtc
                            OR i.BusinessDate <> h.BusinessDate))
                        THROW 51163, ''Membership payment does not match its history.'', 1;
                END');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM dbo.MembershipHistory) OR EXISTS (SELECT 1 FROM dbo.MembershipSettlements)
                    THROW 51164, 'Cannot roll back recorded membership history. Use a forward correction.', 1;
                """);
            migrationBuilder.DropTable(
                name: "MembershipTransactions");

            migrationBuilder.DropTable(
                name: "MembershipHistory");

            migrationBuilder.DropTable(
                name: "MembershipSettlements");
        }
    }
}
