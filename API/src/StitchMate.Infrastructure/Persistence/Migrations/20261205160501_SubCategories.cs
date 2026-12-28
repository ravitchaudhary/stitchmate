using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StitchMate.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SubCategories : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "SubCategoryId",
                table: "Garments",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "GarmentSubCategories",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CategoryId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GarmentSubCategories", x => x.Id);
                    table.ForeignKey(
                        name: "FK_GarmentSubCategories_GarmentCategories_CategoryId",
                        column: x => x.CategoryId,
                        principalTable: "GarmentCategories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Garments_SubCategoryId",
                table: "Garments",
                column: "SubCategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_GarmentSubCategories_CategoryId_Name",
                table: "GarmentSubCategories",
                columns: new[] { "CategoryId", "Name" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Garments_GarmentSubCategories_SubCategoryId",
                table: "Garments",
                column: "SubCategoryId",
                principalTable: "GarmentSubCategories",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Garments_GarmentSubCategories_SubCategoryId",
                table: "Garments");

            migrationBuilder.DropTable(
                name: "GarmentSubCategories");

            migrationBuilder.DropIndex(
                name: "IX_Garments_SubCategoryId",
                table: "Garments");

            migrationBuilder.DropColumn(
                name: "SubCategoryId",
                table: "Garments");
        }
    }
}
