using CodeVerseTrade.Domain.Entities;
using CodeVerseTrade.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CodeVerseTrade.Infrastructure.Data.Configurations;

public sealed class TenantConfig : IEntityTypeConfiguration<Tenant>
{
    public void Configure(EntityTypeBuilder<Tenant> b)
    {
        b.HasKey(x => x.Id);
        b.Property(x => x.Name).HasMaxLength(200).IsRequired();
        b.Property(x => x.RowVersion).IsRowVersion();
    }
}

public sealed class ApplicationUserConfig : IEntityTypeConfiguration<ApplicationUser>
{
    public void Configure(EntityTypeBuilder<ApplicationUser> b)
    {
        b.Property(x => x.FullName).HasMaxLength(200).IsRequired();
        b.HasIndex(x => new { x.TenantId, x.IsActive });
        b.HasOne<Tenant>()
            .WithMany()
            .HasForeignKey(x => x.TenantId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class WarehouseConfig : IEntityTypeConfiguration<Warehouse>
{
    public void Configure(EntityTypeBuilder<Warehouse> b)
    {
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.Property(x => x.Name).HasMaxLength(150).IsRequired();
        b.Property(x => x.Location).HasMaxLength(200);
        b.Property(x => x.RowVersion).IsRowVersion();
        b.HasIndex(x => new { x.TenantId, x.Name }).IsUnique();
        b.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class ProductConfig : IEntityTypeConfiguration<Product>
{
    public void Configure(EntityTypeBuilder<Product> b)
    {
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.Property(x => x.Sku).HasMaxLength(64).IsRequired();
        b.Property(x => x.Barcode).HasMaxLength(64);
        b.Property(x => x.Name).HasMaxLength(250).IsRequired();
        b.Property(x => x.Uom).HasMaxLength(40).IsRequired();
        b.Property(x => x.IqdPrice).HasPrecision(18, 2);
        b.Property(x => x.UsdPrice).HasPrecision(18, 2);
        b.Property(x => x.ReorderLevel).HasPrecision(18, 3);
        b.Property(x => x.RowVersion).IsRowVersion();

        b.HasIndex(x => new { x.TenantId, x.Sku }).IsUnique().HasDatabaseName("UX_Products_Tenant_Sku");
        b.HasIndex(x => new { x.TenantId, x.Barcode })
            .IsUnique()
            .HasFilter("[Barcode] IS NOT NULL")
            .HasDatabaseName("UX_Products_Tenant_Barcode");

        b.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class ProductCostConfig : IEntityTypeConfiguration<ProductCost>
{
    public void Configure(EntityTypeBuilder<ProductCost> b)
    {
        b.HasKey(x => x.Id);
        b.Property(x => x.AverageUnitCost).HasPrecision(18, 4);
        b.Property(x => x.RowVersion).IsRowVersion();
        b.HasIndex(x => new { x.TenantId, x.ProductId }).IsUnique().HasDatabaseName("UX_ProductCosts_Tenant_Product");

        b.HasOne<Product>()
            .WithMany()
            .HasForeignKey(x => new { x.TenantId, x.ProductId })
            .HasPrincipalKey(p => new { p.TenantId, p.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class StockBalanceConfig : IEntityTypeConfiguration<StockBalance>
{
    public void Configure(EntityTypeBuilder<StockBalance> b)
    {
        b.HasKey(x => x.Id);
        b.Property(x => x.Quantity).HasPrecision(18, 3);
        b.Property(x => x.RowVersion).IsRowVersion();
        b.ToTable(t => t.HasCheckConstraint("CK_StockBalances_Quantity_NonNegative", "[Quantity] >= 0"));
        b.HasIndex(x => new { x.TenantId, x.ProductId, x.WarehouseId })
            .IsUnique()
            .HasDatabaseName("UX_StockBalances_Tenant_Product_Warehouse");

        b.HasOne<Product>()
            .WithMany()
            .HasForeignKey(x => new { x.TenantId, x.ProductId })
            .HasPrincipalKey(p => new { p.TenantId, p.Id })
            .OnDelete(DeleteBehavior.Restrict);

        b.HasOne<Warehouse>()
            .WithMany()
            .HasForeignKey(x => new { x.TenantId, x.WarehouseId })
            .HasPrincipalKey(w => new { w.TenantId, w.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class StockMovementConfig : IEntityTypeConfiguration<StockMovement>
{
    public void Configure(EntityTypeBuilder<StockMovement> b)
    {
        b.HasKey(x => x.Id);
        b.Property(x => x.Quantity).HasPrecision(18, 3);
        b.Property(x => x.UnitCostSnapshot).HasPrecision(18, 4);
        b.Property(x => x.ReferenceNumber).HasMaxLength(80).IsRequired();
        b.Property(x => x.IdempotencyKey).HasMaxLength(128);
        b.ToTable(t => t.HasCheckConstraint("CK_StockMovements_Quantity_Positive", "[Quantity] > 0"));
        b.HasIndex(x => new { x.TenantId, x.ProductId, x.CreatedAtUtc });
        b.HasIndex(x => new { x.TenantId, x.CreatedAtUtc }).HasDatabaseName("IX_StockMovements_Tenant_CreatedAtUtc");
        b.HasIndex(x => new { x.TenantId, x.TransferId }).HasFilter("[TransferId] IS NOT NULL");

        b.HasOne<Product>()
            .WithMany()
            .HasForeignKey(x => new { x.TenantId, x.ProductId })
            .HasPrincipalKey(p => new { p.TenantId, p.Id })
            .OnDelete(DeleteBehavior.Restrict);

        b.HasOne<Warehouse>()
            .WithMany()
            .HasForeignKey(x => new { x.TenantId, x.WarehouseId })
            .HasPrincipalKey(w => new { w.TenantId, w.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class CustomerConfig : IEntityTypeConfiguration<Customer>
{
    public void Configure(EntityTypeBuilder<Customer> b)
    {
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.Property(x => x.Name).HasMaxLength(200).IsRequired();
        b.Property(x => x.City).HasMaxLength(120);
        b.Property(x => x.IqdCreditLimit).HasPrecision(18, 2);
        b.Property(x => x.UsdCreditLimit).HasPrecision(18, 2);
        b.Property(x => x.RowVersion).IsRowVersion();
        b.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class CustomerCurrencyBalanceConfig : IEntityTypeConfiguration<CustomerCurrencyBalance>
{
    public void Configure(EntityTypeBuilder<CustomerCurrencyBalance> b)
    {
        b.HasKey(x => x.Id);
        b.Property(x => x.Balance).HasPrecision(18, 2);
        b.Property(x => x.RowVersion).IsRowVersion();
        b.HasIndex(x => new { x.TenantId, x.CustomerId, x.CurrencyCode })
            .IsUnique()
            .HasDatabaseName("UX_CustomerBalances_Tenant_Customer_Currency");

        b.HasOne<Customer>()
            .WithMany()
            .HasForeignKey(x => new { x.TenantId, x.CustomerId })
            .HasPrincipalKey(c => new { c.TenantId, c.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class CustomerLedgerEntryConfig : IEntityTypeConfiguration<CustomerLedgerEntry>
{
    public void Configure(EntityTypeBuilder<CustomerLedgerEntry> b)
    {
        b.HasKey(x => x.Id);
        b.Property(x => x.ReferenceNumber).HasMaxLength(80).IsRequired();
        b.Property(x => x.Description).HasMaxLength(300);
        b.Property(x => x.Debit).HasPrecision(18, 2);
        b.Property(x => x.Credit).HasPrecision(18, 2);
        b.Property(x => x.RunningBalance).HasPrecision(18, 2);
        b.Property(x => x.IdempotencyKey).HasMaxLength(128);
        b.HasIndex(x => new { x.TenantId, x.CustomerId, x.CurrencyCode, x.CreatedAtUtc });
        b.HasIndex(x => new { x.TenantId, x.CurrencyCode, x.CustomerId, x.CreatedAtUtc })
            .HasFilter("[Debit] > 0")
            .HasDatabaseName("IX_CustomerLedger_Tenant_Currency_Debit");
        b.HasIndex(x => new { x.TenantId, x.IdempotencyKey })
            .IsUnique()
            .HasFilter("[IdempotencyKey] IS NOT NULL")
            .HasDatabaseName("UX_CustomerLedger_Tenant_IdempotencyKey");

        b.HasOne<Customer>()
            .WithMany()
            .HasForeignKey(x => new { x.TenantId, x.CustomerId })
            .HasPrincipalKey(c => new { c.TenantId, c.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class SupplierConfig : IEntityTypeConfiguration<Supplier>
{
    public void Configure(EntityTypeBuilder<Supplier> b)
    {
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.Property(x => x.Name).HasMaxLength(200).IsRequired();
        b.Property(x => x.Contact).HasMaxLength(200);
        b.Property(x => x.RowVersion).IsRowVersion();
        b.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class SupplierCurrencyBalanceConfig : IEntityTypeConfiguration<SupplierCurrencyBalance>
{
    public void Configure(EntityTypeBuilder<SupplierCurrencyBalance> b)
    {
        b.HasKey(x => x.Id);
        b.Property(x => x.Balance).HasPrecision(18, 2);
        b.Property(x => x.RowVersion).IsRowVersion();
        b.HasIndex(x => new { x.TenantId, x.SupplierId, x.CurrencyCode })
            .IsUnique()
            .HasDatabaseName("UX_SupplierBalances_Tenant_Supplier_Currency");

        b.HasOne<Supplier>()
            .WithMany()
            .HasForeignKey(x => new { x.TenantId, x.SupplierId })
            .HasPrincipalKey(s => new { s.TenantId, s.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class SupplierLedgerEntryConfig : IEntityTypeConfiguration<SupplierLedgerEntry>
{
    public void Configure(EntityTypeBuilder<SupplierLedgerEntry> b)
    {
        b.HasKey(x => x.Id);
        b.Property(x => x.ReferenceNumber).HasMaxLength(80).IsRequired();
        b.Property(x => x.Description).HasMaxLength(300);
        b.Property(x => x.Credit).HasPrecision(18, 2);
        b.Property(x => x.Debit).HasPrecision(18, 2);
        b.Property(x => x.RunningBalance).HasPrecision(18, 2);
        b.Property(x => x.IdempotencyKey).HasMaxLength(128);
        b.HasIndex(x => new { x.TenantId, x.SupplierId, x.CurrencyCode, x.CreatedAtUtc });
        b.HasIndex(x => new { x.TenantId, x.IdempotencyKey })
            .IsUnique()
            .HasFilter("[IdempotencyKey] IS NOT NULL")
            .HasDatabaseName("UX_SupplierLedger_Tenant_IdempotencyKey");

        b.HasOne<Supplier>()
            .WithMany()
            .HasForeignKey(x => new { x.TenantId, x.SupplierId })
            .HasPrincipalKey(s => new { s.TenantId, s.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class SalesInvoiceConfig : IEntityTypeConfiguration<SalesInvoice>
{
    public void Configure(EntityTypeBuilder<SalesInvoice> b)
    {
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.Property(x => x.InvoiceNumber).HasMaxLength(80).IsRequired();
        b.Property(x => x.InvoiceExchangeRate).HasPrecision(18, 4);
        b.Property(x => x.TotalAmount).HasPrecision(18, 2);
        b.Property(x => x.PaidAmount).HasPrecision(18, 2);
        b.Property(x => x.RemainingAmount).HasPrecision(18, 2);
        b.Property(x => x.TotalCostAtSale).HasPrecision(18, 4);
        b.Property(x => x.IdempotencyKey).HasMaxLength(128).IsRequired();

        b.HasIndex(x => new { x.TenantId, x.IdempotencyKey })
            .IsUnique()
            .HasDatabaseName("UX_SalesInvoices_Tenant_IdempotencyKey");
        b.HasIndex(x => new { x.TenantId, x.CreatedAtUtc })
            .HasDatabaseName("IX_SalesInvoices_Tenant_CreatedAtUtc");
        b.HasIndex(x => new { x.TenantId, x.CurrencyCode, x.IsReturned })
            .HasDatabaseName("IX_SalesInvoices_Tenant_Currency_Returned");

        b.HasOne<Customer>()
            .WithMany()
            .HasForeignKey(x => new { x.TenantId, x.CustomerId })
            .HasPrincipalKey(c => new { c.TenantId, c.Id })
            .OnDelete(DeleteBehavior.Restrict);

        b.HasOne<Warehouse>()
            .WithMany()
            .HasForeignKey(x => new { x.TenantId, x.WarehouseId })
            .HasPrincipalKey(w => new { w.TenantId, w.Id })
            .OnDelete(DeleteBehavior.Restrict);

        b.HasMany(x => x.Lines)
            .WithOne()
            .HasForeignKey(l => new { l.TenantId, l.SalesInvoiceId })
            .HasPrincipalKey(i => new { i.TenantId, i.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class SalesInvoiceLineConfig : IEntityTypeConfiguration<SalesInvoiceLine>
{
    public void Configure(EntityTypeBuilder<SalesInvoiceLine> b)
    {
        b.HasKey(x => x.Id);
        b.Property(x => x.Quantity).HasPrecision(18, 3);
        b.Property(x => x.UnitPrice).HasPrecision(18, 2);
        b.Property(x => x.UnitCostAtSale).HasPrecision(18, 4);
        b.Property(x => x.LineTotal).HasPrecision(18, 2);
        b.ToTable(t => t.HasCheckConstraint("CK_SalesInvoiceLines_Quantity_Positive", "[Quantity] > 0"));

        b.HasOne<Product>()
            .WithMany()
            .HasForeignKey(x => new { x.TenantId, x.ProductId })
            .HasPrincipalKey(p => new { p.TenantId, p.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class PurchaseInvoiceConfig : IEntityTypeConfiguration<PurchaseInvoice>
{
    public void Configure(EntityTypeBuilder<PurchaseInvoice> b)
    {
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.Property(x => x.InvoiceNumber).HasMaxLength(80).IsRequired();
        b.Property(x => x.InvoiceExchangeRate).HasPrecision(18, 4);
        b.Property(x => x.TotalAmount).HasPrecision(18, 2);
        b.Property(x => x.PaidAmount).HasPrecision(18, 2);
        b.Property(x => x.RemainingAmount).HasPrecision(18, 2);
        b.Property(x => x.IdempotencyKey).HasMaxLength(128).IsRequired();

        b.HasIndex(x => new { x.TenantId, x.IdempotencyKey })
            .IsUnique()
            .HasDatabaseName("UX_PurchaseInvoices_Tenant_IdempotencyKey");
        b.HasIndex(x => new { x.TenantId, x.CreatedAtUtc })
            .HasDatabaseName("IX_PurchaseInvoices_Tenant_CreatedAtUtc");

        b.HasOne<Supplier>()
            .WithMany()
            .HasForeignKey(x => new { x.TenantId, x.SupplierId })
            .HasPrincipalKey(s => new { s.TenantId, s.Id })
            .OnDelete(DeleteBehavior.Restrict);

        b.HasOne<Warehouse>()
            .WithMany()
            .HasForeignKey(x => new { x.TenantId, x.WarehouseId })
            .HasPrincipalKey(w => new { w.TenantId, w.Id })
            .OnDelete(DeleteBehavior.Restrict);

        b.HasMany(x => x.Lines)
            .WithOne()
            .HasForeignKey(l => new { l.TenantId, l.PurchaseInvoiceId })
            .HasPrincipalKey(i => new { i.TenantId, i.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class PurchaseInvoiceLineConfig : IEntityTypeConfiguration<PurchaseInvoiceLine>
{
    public void Configure(EntityTypeBuilder<PurchaseInvoiceLine> b)
    {
        b.HasKey(x => x.Id);
        b.Property(x => x.Quantity).HasPrecision(18, 3);
        b.Property(x => x.UnitCost).HasPrecision(18, 4);
        b.Property(x => x.UnitCostInCostCurrency).HasPrecision(18, 4);
        b.Property(x => x.PreReceiptQuantity).HasPrecision(18, 3);
        b.Property(x => x.PreReceiptMwac).HasPrecision(18, 4);
        b.Property(x => x.ReceiptInventoryVersion).HasMaxLength(8);
        b.Property(x => x.LineTotal).HasPrecision(18, 2);
        b.ToTable(t => t.HasCheckConstraint("CK_PurchaseInvoiceLines_Quantity_Positive", "[Quantity] > 0"));

        b.HasOne<Product>()
            .WithMany()
            .HasForeignKey(x => new { x.TenantId, x.ProductId })
            .HasPrincipalKey(p => new { p.TenantId, p.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class CostVarianceAuditConfig : IEntityTypeConfiguration<CostVarianceAudit>
{
    public void Configure(EntityTypeBuilder<CostVarianceAudit> b)
    {
        b.HasKey(x => x.Id);
        b.Property(x => x.ReturnedQuantity).HasPrecision(18, 3);
        b.Property(x => x.OriginalUnitCost).HasPrecision(18, 4);
        b.Property(x => x.CurrentAvgCost).HasPrecision(18, 4);
        b.Property(x => x.VarianceAmount).HasPrecision(18, 4);

        b.HasOne<PurchaseInvoice>()
            .WithMany()
            .HasForeignKey(x => new { x.TenantId, x.PurchaseInvoiceId })
            .HasPrincipalKey(p => new { p.TenantId, p.Id })
            .OnDelete(DeleteBehavior.Restrict);

        b.HasOne<Product>()
            .WithMany()
            .HasForeignKey(x => new { x.TenantId, x.ProductId })
            .HasPrincipalKey(p => new { p.TenantId, p.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class StocktakeSessionConfig : IEntityTypeConfiguration<StocktakeSession>
{
    public void Configure(EntityTypeBuilder<StocktakeSession> b)
    {
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.TenantId, x.Id });

        b.HasOne<Warehouse>()
            .WithMany()
            .HasForeignKey(x => new { x.TenantId, x.WarehouseId })
            .HasPrincipalKey(w => new { w.TenantId, w.Id })
            .OnDelete(DeleteBehavior.Restrict);

        b.HasMany(x => x.Lines)
            .WithOne()
            .HasForeignKey(l => new { l.TenantId, l.StocktakeSessionId })
            .HasPrincipalKey(s => new { s.TenantId, s.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class StocktakeLineConfig : IEntityTypeConfiguration<StocktakeLine>
{
    public void Configure(EntityTypeBuilder<StocktakeLine> b)
    {
        b.HasKey(x => x.Id);
        b.Property(x => x.BookQuantity).HasPrecision(18, 3);
        b.Property(x => x.BookRowVersion).HasMaxLength(8);
        b.Property(x => x.CountedQuantity).HasPrecision(18, 3);
        b.Property(x => x.VarianceQuantity).HasPrecision(18, 3);

        b.HasOne<Product>()
            .WithMany()
            .HasForeignKey(x => new { x.TenantId, x.ProductId })
            .HasPrincipalKey(p => new { p.TenantId, p.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class IdempotencyRecordConfig : IEntityTypeConfiguration<IdempotencyRecord>
{
    public void Configure(EntityTypeBuilder<IdempotencyRecord> b)
    {
        b.HasKey(x => x.Id);
        b.Property(x => x.OperationName).HasMaxLength(100).IsRequired();
        b.Property(x => x.IdempotencyKey).HasMaxLength(128).IsRequired();
        b.Property(x => x.RequestHash).HasMaxLength(128).IsRequired();
        b.Property(x => x.ResponseBodyJson).IsRequired();

        b.HasIndex(x => new { x.TenantId, x.OperationName, x.IdempotencyKey })
            .IsUnique()
            .HasDatabaseName("UX_IdempotencyRecords_Tenant_Op_Key");
    }
}
