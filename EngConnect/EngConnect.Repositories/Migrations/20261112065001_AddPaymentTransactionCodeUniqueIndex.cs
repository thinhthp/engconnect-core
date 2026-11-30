using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EngConnect.Repositories.Migrations
{
    /// <inheritdoc />
    public partial class AddPaymentTransactionCodeUniqueIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ux_payment_transaction_code",
                table: "payment",
                column: "transaction_code",
                unique: true,
                filter: "transaction_code IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_outbox_message_status_locked_until",
                table: "outbox_message",
                columns: new[] { "status", "locked_until" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_payment_transaction_code",
                table: "payment");

            migrationBuilder.DropIndex(
                name: "ix_outbox_message_status_locked_until",
                table: "outbox_message");
        }
    }
}
