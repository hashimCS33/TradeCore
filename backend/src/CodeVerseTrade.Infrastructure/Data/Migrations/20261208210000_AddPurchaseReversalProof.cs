using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CodeVerseTrade.Infrastructure.Data.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261208210000_AddPurchaseReversalProof")]
public sealed class AddPurchaseReversalProof : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>("VoidPaymentCheckpoint", "PurchaseInvoices", nullable: true);
        migrationBuilder.AddColumn<Guid>("LastUnallocatedPaymentId", "SupplierCurrencyBalances", nullable: true);
        migrationBuilder.AddColumn<decimal>("PreReceiptQuantity", "PurchaseInvoiceLines", type: "decimal(18,3)", nullable: true);
        migrationBuilder.AddColumn<decimal>("PreReceiptMwac", "PurchaseInvoiceLines", type: "decimal(18,4)", nullable: true);
        migrationBuilder.AddColumn<byte[]>("ReceiptInventoryVersion", "PurchaseInvoiceLines", type: "varbinary(8)", maxLength: 8, nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn("VoidPaymentCheckpoint", "PurchaseInvoices");
        migrationBuilder.DropColumn("LastUnallocatedPaymentId", "SupplierCurrencyBalances");
        migrationBuilder.DropColumn("PreReceiptQuantity", "PurchaseInvoiceLines");
        migrationBuilder.DropColumn("PreReceiptMwac", "PurchaseInvoiceLines");
        migrationBuilder.DropColumn("ReceiptInventoryVersion", "PurchaseInvoiceLines");
    }
}
