using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NPark.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPricingSchemeHierarchy : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "CategoryId",
                table: "PricingSchemes",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "PricingSchemeCategories",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    PricingSchemeType = table.Column<int>(type: "int", nullable: false),
                    CreatedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ModifiedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PricingSchemeCategories", x => x.Id);
                    table.UniqueConstraint("AK_PricingSchemeCategories_Id_PricingSchemeType", x => new { x.Id, x.PricingSchemeType });
                    table.CheckConstraint("CK_PricingSchemeCategories_Type", "[PricingSchemeType] IN (1, 2, 3)");
                });

            migrationBuilder.CreateIndex(
                name: "IX_PricingSchemes_CategoryId_PricingSchemeType",
                table: "PricingSchemes",
                columns: new[] { "CategoryId", "PricingSchemeType" });

            migrationBuilder.CreateIndex(
                name: "UX_PricingSchemes_CategoryId_Name",
                table: "PricingSchemes",
                columns: new[] { "CategoryId", "Name" },
                unique: true,
                filter: "[CategoryId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_PricingSchemeCategories_Type_Name",
                table: "PricingSchemeCategories",
                columns: new[] { "PricingSchemeType", "Name" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_PricingSchemes_Category_Type",
                table: "PricingSchemes",
                columns: new[] { "CategoryId", "PricingSchemeType" },
                principalTable: "PricingSchemeCategories",
                principalColumns: new[] { "Id", "PricingSchemeType" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_PricingSchemes_Category_Type",
                table: "PricingSchemes");

            migrationBuilder.DropTable(
                name: "PricingSchemeCategories");

            migrationBuilder.DropIndex(
                name: "IX_PricingSchemes_CategoryId_PricingSchemeType",
                table: "PricingSchemes");

            migrationBuilder.DropIndex(
                name: "UX_PricingSchemes_CategoryId_Name",
                table: "PricingSchemes");

            migrationBuilder.DropColumn(
                name: "CategoryId",
                table: "PricingSchemes");
        }
    }
}
