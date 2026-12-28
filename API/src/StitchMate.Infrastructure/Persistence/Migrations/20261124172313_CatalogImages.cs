using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StitchMate.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CatalogImages : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "GuideMediaUrl",
                table: "MeasurementMasters");

            migrationBuilder.DropColumn(
                name: "ImageUrl",
                table: "Garments");

            migrationBuilder.DropColumn(
                name: "ImageUrl",
                table: "FabricVariants");

            migrationBuilder.DropColumn(
                name: "ImageUrl",
                table: "DesignOptions");

            migrationBuilder.AddColumn<Guid>(
                name: "GuideImageId",
                table: "MeasurementMasters",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ImageId",
                table: "Garments",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ImageId",
                table: "FabricVariants",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ImageId",
                table: "DesignOptions",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "OrderId",
                table: "Attachments",
                type: "uniqueidentifier",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "GuideImageId",
                table: "MeasurementMasters");

            migrationBuilder.DropColumn(
                name: "ImageId",
                table: "Garments");

            migrationBuilder.DropColumn(
                name: "ImageId",
                table: "FabricVariants");

            migrationBuilder.DropColumn(
                name: "ImageId",
                table: "DesignOptions");

            migrationBuilder.AddColumn<string>(
                name: "GuideMediaUrl",
                table: "MeasurementMasters",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ImageUrl",
                table: "Garments",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ImageUrl",
                table: "FabricVariants",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ImageUrl",
                table: "DesignOptions",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "OrderId",
                table: "Attachments",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier",
                oldNullable: true);
        }
    }
}
