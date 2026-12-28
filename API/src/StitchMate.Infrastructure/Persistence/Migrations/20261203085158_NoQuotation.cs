using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StitchMate.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class NoQuotation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Quotations no longer exist: an order whose quotation was sent but not yet accepted is simply waiting for payment.
            // Status 6 = Quoted, 7 = AwaitingConfirmation, 2 = QuotationStatus.Sent, 3 = QuotationStatus.Accepted.
            migrationBuilder.Sql("UPDATE [Orders] SET [Status] = 7, [QuotationStatus] = 3 WHERE [Status] = 6 OR ([QuotationStatus] = 2 AND [Status] < 8)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {

        }
    }
}
