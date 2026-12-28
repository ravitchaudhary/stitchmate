using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StitchMate.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OrderManagement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsRush",
                table: "Orders",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "PromisedAtUtc",
                table: "Orders",
                type: "datetime2",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "OrderNotes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Text = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    AuthorUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrderNotes", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Orders_Status_CreatedAtUtc",
                table: "Orders",
                columns: new[] { "Status", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_OrderNotes_OrderId",
                table: "OrderNotes",
                column: "OrderId");
        
            // Orders confirmed before this migration get the date they would have been promised: confirmation plus the longest lead time of their garments.
            migrationBuilder.Sql(@"UPDATE o SET PromisedAtUtc = DATEADD(day, ISNULL((SELECT MAX(g.EstimatedDays) FROM OrderItems i JOIN Garments g ON g.Id = i.GarmentId WHERE i.OrderId = o.Id), 7), o.ConfirmedAtUtc) FROM Orders o WHERE o.ConfirmedAtUtc IS NOT NULL AND o.PromisedAtUtc IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "OrderNotes");

            migrationBuilder.DropIndex(
                name: "IX_Orders_Status_CreatedAtUtc",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "IsRush",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "PromisedAtUtc",
                table: "Orders");
        }
    }
}
