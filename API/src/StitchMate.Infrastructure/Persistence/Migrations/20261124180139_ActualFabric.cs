using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StitchMate.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ActualFabric : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "ActualFabricMeters",
                table: "ProductionTasks",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ActualRecordedAtUtc",
                table: "ProductionTasks",
                type: "datetime2",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ActualFabricMeters",
                table: "ProductionTasks");

            migrationBuilder.DropColumn(
                name: "ActualRecordedAtUtc",
                table: "ProductionTasks");
        }
    }
}
