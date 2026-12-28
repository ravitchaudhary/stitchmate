using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StitchMate.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class FabricBrandsCategories : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "FabricCategoryId",
                table: "Garments",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "BrandId",
                table: "FabricVariants",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "FabricBrands",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    LogoImageId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FabricBrands", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "FabricCategories",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FabricCategories", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "FabricCategoryLinks",
                columns: table => new
                {
                    FabricVariantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FabricCategoryId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FabricCategoryLinks", x => new { x.FabricVariantId, x.FabricCategoryId });
                    table.ForeignKey(
                        name: "FK_FabricCategoryLinks_FabricCategories_FabricCategoryId",
                        column: x => x.FabricCategoryId,
                        principalTable: "FabricCategories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_FabricCategoryLinks_FabricVariants_FabricVariantId",
                        column: x => x.FabricVariantId,
                        principalTable: "FabricVariants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_FabricVariants_BrandId",
                table: "FabricVariants",
                column: "BrandId");

            migrationBuilder.CreateIndex(
                name: "IX_FabricBrands_Name",
                table: "FabricBrands",
                column: "Name");

            migrationBuilder.CreateIndex(
                name: "IX_FabricCategories_Name",
                table: "FabricCategories",
                column: "Name");

            migrationBuilder.CreateIndex(
                name: "IX_FabricCategoryLinks_FabricCategoryId",
                table: "FabricCategoryLinks",
                column: "FabricCategoryId");

            migrationBuilder.AddForeignKey(
                name: "FK_FabricVariants_FabricBrands_BrandId",
                table: "FabricVariants",
                column: "BrandId",
                principalTable: "FabricBrands",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_FabricVariants_FabricBrands_BrandId",
                table: "FabricVariants");

            migrationBuilder.DropTable(
                name: "FabricBrands");

            migrationBuilder.DropTable(
                name: "FabricCategoryLinks");

            migrationBuilder.DropTable(
                name: "FabricCategories");

            migrationBuilder.DropIndex(
                name: "IX_FabricVariants_BrandId",
                table: "FabricVariants");

            migrationBuilder.DropColumn(
                name: "FabricCategoryId",
                table: "Garments");

            migrationBuilder.DropColumn(
                name: "BrandId",
                table: "FabricVariants");
        }
    }
}
