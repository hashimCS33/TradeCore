using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CodeVerseTrade.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddPerformanceIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_StockMovements_Tenant_CreatedAtUtc",
                table: "StockMovements",
                columns: new[] { "TenantId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_SalesInvoices_Tenant_CreatedAtUtc",
                table: "SalesInvoices",
                columns: new[] { "TenantId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_SalesInvoices_Tenant_Currency_Returned",
                table: "SalesInvoices",
                columns: new[] { "TenantId", "CurrencyCode", "IsReturned" });

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseInvoices_Tenant_CreatedAtUtc",
                table: "PurchaseInvoices",
                columns: new[] { "TenantId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_CustomerLedger_Tenant_Currency_Debit",
                table: "CustomerLedgerEntries",
                columns: new[] { "TenantId", "CurrencyCode", "CustomerId", "CreatedAtUtc" },
                filter: "[Debit] > 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_StockMovements_Tenant_CreatedAtUtc",
                table: "StockMovements");

            migrationBuilder.DropIndex(
                name: "IX_SalesInvoices_Tenant_CreatedAtUtc",
                table: "SalesInvoices");

            migrationBuilder.DropIndex(
                name: "IX_SalesInvoices_Tenant_Currency_Returned",
                table: "SalesInvoices");

            migrationBuilder.DropIndex(
                name: "IX_PurchaseInvoices_Tenant_CreatedAtUtc",
                table: "PurchaseInvoices");

            migrationBuilder.DropIndex(
                name: "IX_CustomerLedger_Tenant_Currency_Debit",
                table: "CustomerLedgerEntries");
        }
    }
}
