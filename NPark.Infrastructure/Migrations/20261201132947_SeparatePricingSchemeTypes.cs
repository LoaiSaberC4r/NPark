using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NPark.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class SeparatePricingSchemeTypes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "PricingSchemeType",
                table: "PricingSchemes",
                type: "int",
                nullable: true);

            // Idempotent scripts must compile references to the new column only after the guarded ADD.
            migrationBuilder.Sql($"EXEC(N'{Backfill.Replace("'", "''")}');");

            migrationBuilder.AlterColumn<int>(
                name: "PricingSchemeType",
                table: "PricingSchemes",
                type: "int",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_PricingSchemes_PricingSchemeType",
                table: "PricingSchemes",
                column: "PricingSchemeType");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PricingSchemes_CategoryFields",
                table: "PricingSchemes",
                sql: "([PricingSchemeType] = 1 AND [IsEnterPriceSchema] = 1 AND [IsRepeated] = 0\r\n    AND [Salary] > 0 AND [DurationType] = 1 AND [TotalDays] IS NOT NULL AND [TotalDays] = 1\r\n    AND [TotalHours] IS NULL AND [StartTime] IS NULL AND [EndTime] IS NULL)\r\nOR ([PricingSchemeType] = 2 AND [IsEnterPriceSchema] = 0 AND [IsRepeated] = 0 AND [Salary] >= 0\r\n    AND (([DurationType] = 1 AND [TotalDays] IS NOT NULL AND [TotalDays] > 0 AND [TotalHours] IS NULL)\r\n      OR ([DurationType] = 2 AND [TotalHours] IS NOT NULL AND [TotalHours] > 0 AND [TotalDays] IS NULL)\r\n      OR ([DurationType] = 3 AND ([TotalDays] IS NULL OR [TotalDays] > 0) AND [TotalHours] IS NULL))\r\n    AND (([StartTime] IS NULL AND [EndTime] IS NULL)\r\n      OR ([StartTime] IS NOT NULL AND [EndTime] IS NOT NULL AND [EndTime] > [StartTime])))\r\nOR ([PricingSchemeType] = 3 AND [IsEnterPriceSchema] = 0 AND [IsRepeated] = 1\r\n    AND [Salary] >= 0 AND [DurationType] = 2 AND [TotalHours] IS NOT NULL AND [TotalHours] > 0\r\n    AND [TotalDays] IS NULL AND [StartTime] IS NULL AND [EndTime] IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PricingSchemes_Type",
                table: "PricingSchemes",
                sql: "[PricingSchemeType] IN (1, 2, 3)");

            migrationBuilder.CreateIndex(
                name: "IX_OrderPricingSchemas_Count",
                table: "OrderPricingSchemas",
                column: "Count",
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_OrderPricingSchemas_PositivePosition",
                table: "OrderPricingSchemas",
                sql: "[Count] > 0");
        }

        private const string Backfill = """
            DECLARE @approved TABLE (PricingSchemeId uniqueidentifier PRIMARY KEY);
            IF OBJECT_ID(N'tempdb..#NParkApprovedPricingSubscriptions') IS NOT NULL
                INSERT INTO @approved (PricingSchemeId)
                EXEC sys.sp_executesql N'SELECT PricingSchemeId FROM #NParkApprovedPricingSubscriptions';

            DECLARE @review TABLE
            (
                Id uniqueidentifier PRIMARY KEY,
                ProposedType int NULL,
                Memberships bigint NOT NULL,
                ExitOrders bigint NOT NULL,
                GlobalConfigs bigint NOT NULL
            );

            INSERT INTO @review (Id, ProposedType, Memberships, ExitOrders, GlobalConfigs)
            SELECT p.Id,
                CASE
                    WHEN p.IsEnterPriceSchema = 1 AND p.IsRepeated = 0 AND p.Salary > 0
                        AND p.DurationType = 1 AND p.TotalDays = 1 AND p.TotalHours IS NULL
                        AND p.StartTime IS NULL AND p.EndTime IS NULL
                        AND m.Total = 0 AND o.Total = 0 THEN 1
                    WHEN p.IsEnterPriceSchema = 0 AND p.IsRepeated = 1 AND p.Salary >= 0
                        AND p.DurationType = 2 AND p.TotalHours > 0 AND p.TotalDays IS NULL
                        AND p.StartTime IS NULL AND p.EndTime IS NULL AND m.Total = 0 THEN 3
                    WHEN p.IsEnterPriceSchema = 0 AND p.IsRepeated = 0 AND p.Salary >= 0
                        AND ((p.DurationType = 1 AND p.TotalDays > 0 AND p.TotalHours IS NULL)
                          OR (p.DurationType = 2 AND p.TotalHours > 0 AND p.TotalDays IS NULL)
                          OR (p.DurationType = 3 AND (p.TotalDays IS NULL OR p.TotalDays > 0) AND p.TotalHours IS NULL))
                        AND ((p.StartTime IS NULL AND p.EndTime IS NULL) OR p.EndTime > p.StartTime)
                        AND o.Total = 0 AND (m.Total > 0 OR a.PricingSchemeId IS NOT NULL) THEN 2
                END,
                m.Total, o.Total, c.Total
            FROM dbo.PricingSchemes p
            CROSS APPLY (SELECT COUNT_BIG(*) FROM dbo.ParkingMemberships WHERE PricingSchemeId = p.Id) m(Total)
            CROSS APPLY (SELECT COUNT_BIG(*) FROM dbo.OrderPricingSchemas WHERE PricingSchemaId = p.Id) o(Total)
            CROSS APPLY (SELECT COUNT_BIG(*) FROM dbo.ParkingSystemConfigurations WHERE PricingSchemaId = p.Id) c(Total)
            LEFT JOIN @approved a ON a.PricingSchemeId = p.Id;

            DECLARE @message nvarchar(2048);
            SELECT TOP (1) @message = CONCAT(
                N'PricingScheme.Migration.Conflict. Review PricingSchemeId=', Id, N', memberships=', Memberships,
                N', exit orders=', ExitOrders, N', deprecated configurations=', GlobalConfigs,
                N'. Run docs/PRICING_SCHEME_TYPES_PREFLIGHT.sql for the complete report.')
            FROM @review WHERE ProposedType IS NULL ORDER BY Id;
            IF @message IS NOT NULL THROW 51120, @message, 1;

            SELECT TOP (1) @message = CONCAT(N'Invalid approval for PricingSchemeId=', a.PricingSchemeId,
                N'. Approvals apply only to compatible unused subscription candidates.')
            FROM @approved a LEFT JOIN @review r ON r.Id = a.PricingSchemeId
            WHERE r.Id IS NULL OR r.ProposedType <> 2 OR r.Memberships <> 0 OR r.ExitOrders <> 0
            ORDER BY a.PricingSchemeId;
            IF @message IS NOT NULL THROW 51121, @message, 1;

            SELECT TOP (1) @message = CONCAT(N'Invalid Exit Order position ', [Count], N' (', COUNT_BIG(*),
                N' rows). Review docs/PRICING_SCHEME_TYPES_PREFLIGHT.sql.')
            FROM dbo.OrderPricingSchemas GROUP BY [Count]
            HAVING [Count] <= 0 OR COUNT_BIG(*) > 1 ORDER BY [Count];
            IF @message IS NOT NULL THROW 51122, @message, 1;

            UPDATE p SET [PricingSchemeType] = r.ProposedType
            FROM dbo.PricingSchemes p JOIN @review r ON r.Id = p.Id;
            """;

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_PricingSchemes_PricingSchemeType",
                table: "PricingSchemes");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PricingSchemes_CategoryFields",
                table: "PricingSchemes");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PricingSchemes_Type",
                table: "PricingSchemes");

            migrationBuilder.DropIndex(
                name: "IX_OrderPricingSchemas_Count",
                table: "OrderPricingSchemas");

            migrationBuilder.DropCheckConstraint(
                name: "CK_OrderPricingSchemas_PositivePosition",
                table: "OrderPricingSchemas");

            migrationBuilder.DropColumn(
                name: "PricingSchemeType",
                table: "PricingSchemes");
        }
    }
}
