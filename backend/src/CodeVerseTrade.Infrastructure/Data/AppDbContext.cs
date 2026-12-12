using CodeVerseTrade.Application.Abstractions;
using CodeVerseTrade.Domain.Entities;
using CodeVerseTrade.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace CodeVerseTrade.Infrastructure.Data;

public sealed class AppDbContext(
    DbContextOptions<AppDbContext> options,
    ITenantContext tenantContext)
    : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>(options)
{
    public Guid CurrentTenantId => tenantContext.TenantId;

    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<Warehouse> Warehouses => Set<Warehouse>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<ProductCost> ProductCosts => Set<ProductCost>();
    public DbSet<StockBalance> StockBalances => Set<StockBalance>();
    public DbSet<StockMovement> StockMovements => Set<StockMovement>();

    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<CustomerCurrencyBalance> CustomerCurrencyBalances => Set<CustomerCurrencyBalance>();
    public DbSet<CustomerLedgerEntry> CustomerLedgerEntries => Set<CustomerLedgerEntry>();

    public DbSet<Supplier> Suppliers => Set<Supplier>();
    public DbSet<SupplierCurrencyBalance> SupplierCurrencyBalances => Set<SupplierCurrencyBalance>();
    public DbSet<SupplierLedgerEntry> SupplierLedgerEntries => Set<SupplierLedgerEntry>();

    public DbSet<SalesInvoice> SalesInvoices => Set<SalesInvoice>();
    public DbSet<SalesInvoiceLine> SalesInvoiceLines => Set<SalesInvoiceLine>();
    public DbSet<PurchaseInvoice> PurchaseInvoices => Set<PurchaseInvoice>();
    public DbSet<PurchaseInvoiceLine> PurchaseInvoiceLines => Set<PurchaseInvoiceLine>();
    public DbSet<CostVarianceAudit> CostVarianceAudits => Set<CostVarianceAudit>();
    public DbSet<StocktakeSession> StocktakeSessions => Set<StocktakeSession>();
    public DbSet<StocktakeLine> StocktakeLines => Set<StocktakeLine>();
    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);

        // Global defense-in-depth tenant query filters on every tenant-scoped entity
        builder.Entity<Warehouse>().HasQueryFilter(e => e.TenantId == CurrentTenantId);
        builder.Entity<Product>().HasQueryFilter(e => e.TenantId == CurrentTenantId);
        builder.Entity<ProductCost>().HasQueryFilter(e => e.TenantId == CurrentTenantId);
        builder.Entity<StockBalance>().HasQueryFilter(e => e.TenantId == CurrentTenantId);
        builder.Entity<StockMovement>().HasQueryFilter(e => e.TenantId == CurrentTenantId);
        builder.Entity<Customer>().HasQueryFilter(e => e.TenantId == CurrentTenantId);
        builder.Entity<CustomerCurrencyBalance>().HasQueryFilter(e => e.TenantId == CurrentTenantId);
        builder.Entity<CustomerLedgerEntry>().HasQueryFilter(e => e.TenantId == CurrentTenantId);
        builder.Entity<Supplier>().HasQueryFilter(e => e.TenantId == CurrentTenantId);
        builder.Entity<SupplierCurrencyBalance>().HasQueryFilter(e => e.TenantId == CurrentTenantId);
        builder.Entity<SupplierLedgerEntry>().HasQueryFilter(e => e.TenantId == CurrentTenantId);
        builder.Entity<SalesInvoice>().HasQueryFilter(e => e.TenantId == CurrentTenantId);
        builder.Entity<SalesInvoiceLine>().HasQueryFilter(e => e.TenantId == CurrentTenantId);
        builder.Entity<PurchaseInvoice>().HasQueryFilter(e => e.TenantId == CurrentTenantId);
        builder.Entity<PurchaseInvoiceLine>().HasQueryFilter(e => e.TenantId == CurrentTenantId);
        builder.Entity<CostVarianceAudit>().HasQueryFilter(e => e.TenantId == CurrentTenantId);
        builder.Entity<StocktakeSession>().HasQueryFilter(e => e.TenantId == CurrentTenantId);
        builder.Entity<StocktakeLine>().HasQueryFilter(e => e.TenantId == CurrentTenantId);
        builder.Entity<IdempotencyRecord>().HasQueryFilter(e => e.TenantId == CurrentTenantId);
    }
}
