using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StitchMate.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Locations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "CityId",
                table: "ServiceAreas",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CountryId",
                table: "ServiceAreas",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "DistrictId",
                table: "ServiceAreas",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "StateId",
                table: "ServiceAreas",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "GeoCountries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    Code = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: true),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GeoCountries", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "GeoStates",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CountryId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    Code = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: true),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GeoStates", x => x.Id);
                    table.ForeignKey(
                        name: "FK_GeoStates_GeoCountries_CountryId",
                        column: x => x.CountryId,
                        principalTable: "GeoCountries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "GeoDistricts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    StateId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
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
                    table.PrimaryKey("PK_GeoDistricts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_GeoDistricts_GeoStates_StateId",
                        column: x => x.StateId,
                        principalTable: "GeoStates",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "GeoCities",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DistrictId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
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
                    table.PrimaryKey("PK_GeoCities", x => x.Id);
                    table.ForeignKey(
                        name: "FK_GeoCities_GeoDistricts_DistrictId",
                        column: x => x.DistrictId,
                        principalTable: "GeoDistricts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ServiceAreas_CityId",
                table: "ServiceAreas",
                column: "CityId");

            migrationBuilder.CreateIndex(
                name: "IX_ServiceAreas_CountryId",
                table: "ServiceAreas",
                column: "CountryId");

            migrationBuilder.CreateIndex(
                name: "IX_ServiceAreas_DistrictId",
                table: "ServiceAreas",
                column: "DistrictId");

            migrationBuilder.CreateIndex(
                name: "IX_ServiceAreas_StateId",
                table: "ServiceAreas",
                column: "StateId");

            migrationBuilder.CreateIndex(
                name: "IX_GeoCities_DistrictId_Name",
                table: "GeoCities",
                columns: new[] { "DistrictId", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_GeoCountries_Name",
                table: "GeoCountries",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_GeoDistricts_StateId_Name",
                table: "GeoDistricts",
                columns: new[] { "StateId", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_GeoStates_CountryId_Name",
                table: "GeoStates",
                columns: new[] { "CountryId", "Name" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_ServiceAreas_GeoCities_CityId",
                table: "ServiceAreas",
                column: "CityId",
                principalTable: "GeoCities",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ServiceAreas_GeoCountries_CountryId",
                table: "ServiceAreas",
                column: "CountryId",
                principalTable: "GeoCountries",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ServiceAreas_GeoDistricts_DistrictId",
                table: "ServiceAreas",
                column: "DistrictId",
                principalTable: "GeoDistricts",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ServiceAreas_GeoStates_StateId",
                table: "ServiceAreas",
                column: "StateId",
                principalTable: "GeoStates",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ServiceAreas_GeoCities_CityId",
                table: "ServiceAreas");

            migrationBuilder.DropForeignKey(
                name: "FK_ServiceAreas_GeoCountries_CountryId",
                table: "ServiceAreas");

            migrationBuilder.DropForeignKey(
                name: "FK_ServiceAreas_GeoDistricts_DistrictId",
                table: "ServiceAreas");

            migrationBuilder.DropForeignKey(
                name: "FK_ServiceAreas_GeoStates_StateId",
                table: "ServiceAreas");

            migrationBuilder.DropTable(
                name: "GeoCities");

            migrationBuilder.DropTable(
                name: "GeoDistricts");

            migrationBuilder.DropTable(
                name: "GeoStates");

            migrationBuilder.DropTable(
                name: "GeoCountries");

            migrationBuilder.DropIndex(
                name: "IX_ServiceAreas_CityId",
                table: "ServiceAreas");

            migrationBuilder.DropIndex(
                name: "IX_ServiceAreas_CountryId",
                table: "ServiceAreas");

            migrationBuilder.DropIndex(
                name: "IX_ServiceAreas_DistrictId",
                table: "ServiceAreas");

            migrationBuilder.DropIndex(
                name: "IX_ServiceAreas_StateId",
                table: "ServiceAreas");

            migrationBuilder.DropColumn(
                name: "CityId",
                table: "ServiceAreas");

            migrationBuilder.DropColumn(
                name: "CountryId",
                table: "ServiceAreas");

            migrationBuilder.DropColumn(
                name: "DistrictId",
                table: "ServiceAreas");

            migrationBuilder.DropColumn(
                name: "StateId",
                table: "ServiceAreas");
        }
    }
}
