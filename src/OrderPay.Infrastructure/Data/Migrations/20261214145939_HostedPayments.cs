using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OrderPay.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class HostedPayments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "ExpiresAt",
                table: "PaymentTransactions",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PaymentPageUrl",
                table: "PaymentTransactions",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProviderToken",
                table: "PaymentTransactions",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_PaymentTransactions_ProviderToken",
                table: "PaymentTransactions",
                column: "ProviderToken",
                unique: true,
                filter: "[ProviderToken] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_PaymentTransactions_ProviderToken",
                table: "PaymentTransactions");

            migrationBuilder.DropColumn(
                name: "ExpiresAt",
                table: "PaymentTransactions");

            migrationBuilder.DropColumn(
                name: "PaymentPageUrl",
                table: "PaymentTransactions");

            migrationBuilder.DropColumn(
                name: "ProviderToken",
                table: "PaymentTransactions");
        }
    }
}
