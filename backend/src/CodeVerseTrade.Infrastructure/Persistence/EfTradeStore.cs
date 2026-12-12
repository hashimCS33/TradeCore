using CodeVerseTrade.Application.Abstractions;
using CodeVerseTrade.Domain.Entities;
using CodeVerseTrade.Domain.Enums;
using CodeVerseTrade.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace CodeVerseTrade.Infrastructure.Persistence;

public sealed class EfTradeStore(AppDbContext db, ITenantContext tenantContext) : ITradeStore
{
    public Task<Tenant?> GetTenantAsync(Guid tenantId, CancellationToken ct = default) =>
        db.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == tenantId, ct);

    public async Task<IReadOnlyList<Warehouse>> ListWarehousesAsync(CancellationToken ct = default) =>
        await db.Warehouses.AsNoTracking().Where(w => w.IsActive).OrderBy(w => w.Name).ToListAsync(ct);

    public Task<Warehouse?> GetWarehouseAsync(Guid warehouseId, CancellationToken ct = default) =>
        db.Warehouses.AsNoTracking().FirstOrDefaultAsync(w => w.Id == warehouseId, ct);

    public Task<Warehouse?> GetWarehouseByNameAsync(string name, CancellationToken ct = default) =>
        db.Warehouses.AsNoTracking().FirstOrDefaultAsync(w => w.Name == name, ct);

    public Task<bool> HasPositiveWarehouseStockAsync(Guid warehouseId, CancellationToken ct = default) =>
        db.StockBalances.AsNoTracking().AnyAsync(b => b.WarehouseId == warehouseId && b.Quantity > 0m, ct);

    public async Task<IReadOnlyList<Product>> ListProductsAsync(CancellationToken ct = default) =>
        await db.Products.AsNoTracking().Where(p => !p.IsArchived).OrderBy(p => p.Name).ToListAsync(ct);

    public Task<Product?> GetProductByIdAsync(Guid productId, CancellationToken ct = default) =>
        db.Products.AsNoTracking().FirstOrDefaultAsync(p => p.Id == productId, ct);

    public Task<Product?> GetProductBySkuAsync(string sku, CancellationToken ct = default) =>
        db.Products.AsNoTracking().FirstOrDefaultAsync(p => p.Sku == sku, ct);

    public Task<Product?> GetProductByBarcodeAsync(string barcode, CancellationToken ct = default) =>
        db.Products.AsNoTracking().FirstOrDefaultAsync(p => p.Barcode == barcode, ct);

    public async Task<IReadOnlyList<ProductCost>> ListProductCostsAsync(CancellationToken ct = default) =>
        await db.ProductCosts.AsNoTracking().ToListAsync(ct);

    public async Task<IReadOnlyList<StockBalance>> ListStockBalancesAsync(CancellationToken ct = default) =>
        await db.StockBalances.AsNoTracking().ToListAsync(ct);

    public async Task<IReadOnlyList<StockMovement>> ListRecentMovementsAsync(int take, CancellationToken ct = default) =>
        await db.StockMovements.AsNoTracking()
            .OrderByDescending(m => m.CreatedAtUtc)
            .Take(take)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<Customer>> ListCustomersAsync(CancellationToken ct = default) =>
        await db.Customers.AsNoTracking().Where(c => c.IsActive).OrderBy(c => c.Name).ToListAsync(ct);

    public Task<Customer?> GetCustomerByIdAsync(Guid customerId, CancellationToken ct = default) =>
        db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == customerId, ct);

    public async Task<IReadOnlyList<CustomerCurrencyBalance>> ListCustomerBalancesAsync(CancellationToken ct = default) =>
        await db.CustomerCurrencyBalances.AsNoTracking().ToListAsync(ct);

    public async Task<IReadOnlyList<CustomerLedgerEntry>> ListCustomerLedgerAsync(
        Guid customerId,
        CurrencyCode currency,
        CancellationToken ct = default) =>
        await db.CustomerLedgerEntries.AsNoTracking()
            .Where(e => e.CustomerId == customerId && e.CurrencyCode == currency)
            .OrderBy(e => e.CreatedAtUtc)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<CustomerLedgerEntry>> ListAllCustomerLedgerAsync(
        CurrencyCode currency,
        CancellationToken ct = default) =>
        await db.CustomerLedgerEntries.AsNoTracking()
            .Where(e => e.CurrencyCode == currency)
            .OrderBy(e => e.CreatedAtUtc)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<Supplier>> ListSuppliersAsync(CancellationToken ct = default) =>
        await db.Suppliers.AsNoTracking().Where(s => s.IsActive).OrderBy(s => s.Name).ToListAsync(ct);

    public Task<Supplier?> GetSupplierByIdAsync(Guid supplierId, CancellationToken ct = default) =>
        db.Suppliers.AsNoTracking().FirstOrDefaultAsync(s => s.Id == supplierId, ct);

    public async Task<IReadOnlyList<SupplierCurrencyBalance>> ListSupplierBalancesAsync(CancellationToken ct = default) =>
        await db.SupplierCurrencyBalances.AsNoTracking().ToListAsync(ct);

    public async Task<IReadOnlyList<SalesInvoice>> ListSalesInvoicesAsync(CancellationToken ct = default) =>
        await db.SalesInvoices.AsNoTracking()
            .OrderByDescending(i => i.CreatedAtUtc)
            .ToListAsync(ct);

    public async Task<(IReadOnlyList<SalesInvoice> Items, int TotalCount)> ListSalesInvoicesPagedAsync(
        int page,
        int pageSize,
        CancellationToken ct = default)
    {
        var query = db.SalesInvoices.AsNoTracking();
        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(i => i.CreatedAtUtc)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);
        return (items, total);
    }

    public Task<SalesInvoice?> GetSalesInvoiceWithLinesAsync(Guid invoiceId, CancellationToken ct = default) =>
        db.SalesInvoices
            .Include(i => i.Lines)
            .FirstOrDefaultAsync(i => i.Id == invoiceId, ct);

    public async Task<IReadOnlyList<PurchaseInvoice>> ListPurchaseInvoicesAsync(CancellationToken ct = default) =>
        await db.PurchaseInvoices.AsNoTracking()
            .OrderByDescending(i => i.CreatedAtUtc)
            .ToListAsync(ct);

    public async Task<(IReadOnlyList<PurchaseInvoice> Items, int TotalCount)> ListPurchaseInvoicesPagedAsync(
        int page,
        int pageSize,
        CancellationToken ct = default)
    {
        var query = db.PurchaseInvoices.AsNoTracking();
        var total = await query.CountAsync(ct);
        var items = await query
            .Include(i => i.Lines)
            .OrderByDescending(i => i.CreatedAtUtc)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);
        return (items, total);
    }

    public Task<PurchaseInvoice?> GetPurchaseInvoiceWithLinesAsync(Guid purchaseId, CancellationToken ct = default) =>
        db.PurchaseInvoices.AsNoTracking()
            .Include(i => i.Lines)
            .FirstOrDefaultAsync(i => i.Id == purchaseId, ct);

    public Task<bool> HasSubsequentStockOutAsync(Guid productId, DateTime afterUtc, CancellationToken ct = default) =>
        db.StockMovements.AsNoTracking()
            .AnyAsync(m =>
                m.ProductId == productId &&
                m.CreatedAtUtc > afterUtc &&
                (m.Type == MovementType.SaleOut ||
                 m.Type == MovementType.PurchaseReturnOut ||
                 m.Type == MovementType.AdjustmentOut),
                ct);

    public async Task MarkUnallocatedPurchasesAsPartiallySoldAsync(
        IReadOnlyCollection<Guid> productIds,
        DateTime saleUtc,
        CancellationToken ct = default)
    {
        if (productIds.Count == 0)
            return;

        var candidates = await db.PurchaseInvoices
            .Where(p => p.Status == PurchaseStatus.Unallocated
                     && p.CreatedAtUtc <= saleUtc
                     && p.Lines.Any(l => productIds.Contains(l.ProductId)))
            .ToListAsync(ct);

        foreach (var purchase in candidates)
            purchase.Status = PurchaseStatus.PartiallySold;
    }

    public async Task<IReadOnlyList<StocktakeSession>> ListStocktakesAsync(CancellationToken ct = default) =>
        await db.StocktakeSessions.AsNoTracking()
            .Include(s => s.Lines)
            .OrderByDescending(s => s.CreatedAtUtc)
            .ToListAsync(ct);

    public async Task<DashboardAggregates> GetDashboardAggregatesAsync(CancellationToken ct = default)
    {
        var salesByCurr = await db.SalesInvoices.AsNoTracking()
            .Where(s => !s.IsReturned)
            .GroupBy(s => s.CurrencyCode)
            .Select(g => new { Currency = g.Key, Total = g.Sum(x => x.TotalAmount) })
            .ToListAsync(ct);

        // Debts only: one party's credit balance must not reduce what others owe.
        var recByCurr = await db.CustomerCurrencyBalances.AsNoTracking()
            .Where(b => b.Balance > 0m)
            .GroupBy(b => b.CurrencyCode)
            .Select(g => new { Currency = g.Key, Total = g.Sum(x => x.Balance) })
            .ToListAsync(ct);

        var payByCurr = await db.SupplierCurrencyBalances.AsNoTracking()
            .Where(b => b.Balance > 0m)
            .GroupBy(b => b.CurrencyCode)
            .Select(g => new { Currency = g.Key, Total = g.Sum(x => x.Balance) })
            .ToListAsync(ct);

        var lowStockCount = await db.Products.AsNoTracking()
            .Where(p => !p.IsArchived)
            .CountAsync(p =>
                (db.StockBalances
                    .Where(b => b.ProductId == p.Id)
                    .Sum(b => (decimal?)b.Quantity) ?? 0m) <= p.ReorderLevel,
                ct);

        var productCount = await db.Products.AsNoTracking().CountAsync(p => !p.IsArchived, ct);
        var warehouseCount = await db.Warehouses.AsNoTracking().CountAsync(w => w.IsActive, ct);

        return new DashboardAggregates(
            TotalSalesIqd: salesByCurr.FirstOrDefault(x => x.Currency == CurrencyCode.IQD)?.Total ?? 0m,
            TotalSalesUsd: salesByCurr.FirstOrDefault(x => x.Currency == CurrencyCode.USD)?.Total ?? 0m,
            TotalReceivablesIqd: recByCurr.FirstOrDefault(x => x.Currency == CurrencyCode.IQD)?.Total ?? 0m,
            TotalReceivablesUsd: recByCurr.FirstOrDefault(x => x.Currency == CurrencyCode.USD)?.Total ?? 0m,
            TotalPayablesIqd: payByCurr.FirstOrDefault(x => x.Currency == CurrencyCode.IQD)?.Total ?? 0m,
            TotalPayablesUsd: payByCurr.FirstOrDefault(x => x.Currency == CurrencyCode.USD)?.Total ?? 0m,
            LowStockCount: lowStockCount,
            ProductCount: productCount,
            WarehouseCount: warehouseCount);
    }

    public async Task<IReadOnlyList<DailySalesAggregate>> GetWeeklySalesAsync(DateTime weekStartUtc, CancellationToken ct = default)
    {
        var weekEndUtc = weekStartUtc.AddDays(7);

        // Local midnight falls on a whole UTC hour, so each 24-hour bucket starts at local midnight.
        return await db.SalesInvoices.AsNoTracking()
            .Where(s => !s.IsReturned && s.CreatedAtUtc >= weekStartUtc && s.CreatedAtUtc < weekEndUtc)
            .GroupBy(s => EF.Functions.DateDiffHour(weekStartUtc, s.CreatedAtUtc) / 24)
            .Select(g => new DailySalesAggregate(
                g.Key,
                g.Sum(s => s.CurrencyCode == CurrencyCode.IQD ? s.TotalAmount : 0m),
                g.Sum(s => s.CurrencyCode == CurrencyCode.USD ? s.TotalAmount : 0m)))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<WarehouseValuationAggregate>> GetWarehouseValuationsAsync(CancellationToken ct = default)
    {
        var warehouses = await db.Warehouses.AsNoTracking().OrderBy(w => w.Name).ToListAsync(ct);
        var grouped = await (
            from b in db.StockBalances.AsNoTracking()
            join c in db.ProductCosts.AsNoTracking() on b.ProductId equals c.ProductId
            group new { b.Quantity, Value = b.Quantity * c.AverageUnitCost } by new { b.WarehouseId, c.CostCurrencyCode }
            into g
            select new
            {
                g.Key.WarehouseId,
                g.Key.CostCurrencyCode,
                Qty = g.Sum(x => x.Quantity),
                Val = g.Sum(x => x.Value)
            }).ToListAsync(ct);

        return warehouses.Select(w =>
        {
            var rows = grouped.Where(g => g.WarehouseId == w.Id).ToList();
            return new WarehouseValuationAggregate(
                w.Id,
                w.Name,
                rows.Sum(r => r.Qty),
                rows.Where(r => r.CostCurrencyCode == CurrencyCode.IQD).Sum(r => r.Val),
                rows.Where(r => r.CostCurrencyCode == CurrencyCode.USD).Sum(r => r.Val));
        }).ToList();
    }

    public async Task<IReadOnlyList<SalesProfitAggregate>> GetSalesProfitAggregatesAsync(
        DateTime? fromUtc = null,
        DateTime? toUtcExclusive = null,
        CancellationToken ct = default)
    {
        var query = db.SalesInvoices.AsNoTracking();
        if (fromUtc.HasValue)
            query = query.Where(i => i.CreatedAtUtc >= fromUtc.Value);
        if (toUtcExclusive.HasValue)
            query = query.Where(i => i.CreatedAtUtc < toUtcExclusive.Value);

        var grouped = await query
            .GroupBy(i => i.CurrencyCode)
            .Select(g => new SalesProfitAggregate(
                g.Key,
                g.Count(),
                g.Sum(i => i.TotalAmount),
                g.Where(i => i.IsReturned).Sum(i => i.TotalAmount),
                g.Where(i => !i.IsReturned).Sum(i => i.TotalAmount),
                g.Where(i => !i.IsReturned).Sum(i => i.TotalCostAtSale)))
            .ToListAsync(ct);

        return grouped;
    }

    public async Task<IReadOnlyList<CustomerLedgerEntry>> ListOpenCustomerDebitEntriesAsync(
        CurrencyCode currency,
        CancellationToken ct = default)
    {
        return await db.CustomerLedgerEntries.AsNoTracking()
            .Where(e =>
                e.CurrencyCode == currency &&
                e.Debit > 0m &&
                db.CustomerCurrencyBalances.Any(b =>
                    b.CustomerId == e.CustomerId &&
                    b.CurrencyCode == currency &&
                    b.Balance > 0m))
            .OrderByDescending(e => e.CreatedAtUtc)
            .ToListAsync(ct);
    }

    public Task<Customer?> LockCustomerAsync(Guid customerId, CancellationToken ct = default) =>
        db.Customers
            .FromSqlInterpolated($"""
                SELECT * FROM [Customers] WITH (UPDLOCK, ROWLOCK)
                WHERE [TenantId] = {tenantContext.TenantId} AND [Id] = {customerId}
                """)
            .FirstOrDefaultAsync(ct);

    public Task<Supplier?> LockSupplierAsync(Guid supplierId, CancellationToken ct = default) =>
        db.Suppliers
            .FromSqlInterpolated($"""
                SELECT * FROM [Suppliers] WITH (UPDLOCK, ROWLOCK)
                WHERE [TenantId] = {tenantContext.TenantId} AND [Id] = {supplierId}
                """)
            .FirstOrDefaultAsync(ct);

    public Task<Product?> LockProductAsync(Guid productId, CancellationToken ct = default) =>
        db.Products
            .FromSqlInterpolated($"""
                SELECT * FROM [Products] WITH (UPDLOCK, ROWLOCK)
                WHERE [TenantId] = {tenantContext.TenantId} AND [Id] = {productId}
                """)
            .FirstOrDefaultAsync(ct);

    public Task<SalesInvoice?> LockSalesInvoiceWithLinesAsync(Guid invoiceId, CancellationToken ct = default) =>
        db.SalesInvoices
            .FromSqlInterpolated($"""
                SELECT * FROM [SalesInvoices] WITH (UPDLOCK, ROWLOCK)
                WHERE [TenantId] = {tenantContext.TenantId} AND [Id] = {invoiceId}
                """)
            .Include(x => x.Lines)
            .FirstOrDefaultAsync(ct);

    public Task<PurchaseInvoice?> LockPurchaseInvoiceWithLinesAsync(Guid purchaseId, CancellationToken ct = default) =>
        db.PurchaseInvoices
            .FromSqlInterpolated($"""
                SELECT * FROM [PurchaseInvoices] WITH (UPDLOCK, ROWLOCK)
                WHERE [TenantId] = {tenantContext.TenantId} AND [Id] = {purchaseId}
                """)
            .Include(x => x.Lines)
            .FirstOrDefaultAsync(ct);

    public Task<StocktakeSession?> LockStocktakeWithLinesAsync(Guid sessionId, CancellationToken ct = default) =>
        db.StocktakeSessions
            .FromSqlInterpolated($"""
                SELECT * FROM [StocktakeSessions] WITH (UPDLOCK, ROWLOCK)
                WHERE [TenantId] = {tenantContext.TenantId} AND [Id] = {sessionId}
                """)
            .Include(x => x.Lines)
            .FirstOrDefaultAsync(ct);

    public Task<StockBalance?> FindAndLockStockBalanceAsync(Guid productId, Guid warehouseId, CancellationToken ct = default) =>
        db.StockBalances
            .FromSqlInterpolated($"""
                SELECT * FROM [StockBalances] WITH (UPDLOCK, ROWLOCK)
                WHERE [TenantId] = {tenantContext.TenantId}
                  AND [ProductId] = {productId}
                  AND [WarehouseId] = {warehouseId}
                """)
            .FirstOrDefaultAsync(ct);

    public Task<bool> HasNonzeroCustomerBalanceAsync(Guid customerId, CancellationToken ct = default) =>
        db.CustomerCurrencyBalances.AsNoTracking().AnyAsync(x => x.CustomerId == customerId && x.Balance != 0m, ct);

    public Task<bool> HasNonzeroSupplierBalanceAsync(Guid supplierId, CancellationToken ct = default) =>
        db.SupplierCurrencyBalances.AsNoTracking().AnyAsync(x => x.SupplierId == supplierId && x.Balance != 0m, ct);

    public Task<bool> HasPositiveProductStockAsync(Guid productId, CancellationToken ct = default) =>
        db.StockBalances.AsNoTracking().AnyAsync(x => x.ProductId == productId && x.Quantity > 0m, ct);

    /// <summary>
    /// Ensures the StockBalance row exists and acquires an exclusive row lock (UPDLOCK, ROWLOCK)
    /// inside the active ReadCommitted transaction. If two transactions race on the very first insert,
    /// the unique index UX_StockBalances_Tenant_Product_Warehouse triggers SQL 2601/2627 which
    /// SqlTransactionRunner retries cleanly.
    /// </summary>
    public async Task<StockBalance> EnsureAndLockStockBalanceAsync(
        Guid productId,
        Guid warehouseId,
        CancellationToken ct = default)
    {
        var tenantId = tenantContext.TenantId;
        var balance = await FindAndLockStockBalanceAsync(productId, warehouseId, ct);

        if (balance is not null)
            return balance;

        var newId = Guid.NewGuid();
        var now = DateTime.UtcNow;
        await db.Database.ExecuteSqlInterpolatedAsync($@"
            INSERT INTO [StockBalances] ([Id], [TenantId], [ProductId], [WarehouseId], [Quantity], [UpdatedAtUtc])
            VALUES ({newId}, {tenantId}, {productId}, {warehouseId}, {0m}, {now})", ct);

        return await db.StockBalances
            .FromSqlInterpolated($@"
                SELECT * FROM [StockBalances] WITH (UPDLOCK, ROWLOCK)
                WHERE [TenantId] = {tenantId}
                  AND [ProductId] = {productId}
                  AND [WarehouseId] = {warehouseId}")
            .FirstAsync(ct);
    }

    public async Task<ProductCost> LockProductCostAsync(Guid productId, CancellationToken ct = default)
    {
        var tenantId = tenantContext.TenantId;
        return await db.ProductCosts
            .FromSqlInterpolated($@"
                SELECT * FROM [ProductCosts] WITH (UPDLOCK, ROWLOCK)
                WHERE [TenantId] = {tenantId}
                  AND [ProductId] = {productId}")
            .FirstAsync(ct);
    }

    public async Task<decimal> GetTotalTenantProductStockLockedAsync(Guid productId, CancellationToken ct = default)
    {
        var tenantId = tenantContext.TenantId;
        var rows = await db.StockBalances
            .FromSqlInterpolated($@"
                SELECT * FROM [StockBalances] WITH (UPDLOCK, ROWLOCK)
                WHERE [TenantId] = {tenantId}
                  AND [ProductId] = {productId}")
            .ToListAsync(ct);
        return rows.Sum(r => r.Quantity);
    }

    public Task<byte[]> GetLatestStockBalanceVersionAsync(Guid productId, CancellationToken ct = default) =>
        db.StockBalances.AsNoTracking()
            .Where(b => b.ProductId == productId)
            .OrderByDescending(b => b.RowVersion)
            .Select(b => b.RowVersion)
            .FirstAsync(ct);

    public async Task<CustomerCurrencyBalance> LockCustomerBalanceAsync(
        Guid customerId,
        CurrencyCode currency,
        CancellationToken ct = default)
    {
        var tenantId = tenantContext.TenantId;
        var currencyInt = (int)currency;
        return await db.CustomerCurrencyBalances
            .FromSqlInterpolated($@"
                SELECT * FROM [CustomerCurrencyBalances] WITH (UPDLOCK, ROWLOCK)
                WHERE [TenantId] = {tenantId}
                  AND [CustomerId] = {customerId}
                  AND [CurrencyCode] = {currencyInt}")
            .FirstAsync(ct);
    }

    public async Task<SupplierCurrencyBalance> LockSupplierBalanceAsync(
        Guid supplierId,
        CurrencyCode currency,
        CancellationToken ct = default)
    {
        var tenantId = tenantContext.TenantId;
        var currencyInt = (int)currency;
        return await db.SupplierCurrencyBalances
            .FromSqlInterpolated($@"
                SELECT * FROM [SupplierCurrencyBalances] WITH (UPDLOCK, ROWLOCK)
                WHERE [TenantId] = {tenantId}
                  AND [SupplierId] = {supplierId}
                  AND [CurrencyCode] = {currencyInt}")
            .FirstAsync(ct);
    }

    public Task<Product?> GetProductForUpdateAsync(Guid productId, CancellationToken ct = default) =>
        db.Products.FirstOrDefaultAsync(p => p.Id == productId, ct);

    public Task<Warehouse?> GetWarehouseForUpdateAsync(Guid warehouseId, CancellationToken ct = default) =>
        db.Warehouses.FirstOrDefaultAsync(w => w.Id == warehouseId, ct);

    public Task<Customer?> GetCustomerForUpdateAsync(Guid customerId, CancellationToken ct = default) =>
        db.Customers.FirstOrDefaultAsync(c => c.Id == customerId, ct);

    public Task<Supplier?> GetSupplierForUpdateAsync(Guid supplierId, CancellationToken ct = default) =>
        db.Suppliers.FirstOrDefaultAsync(s => s.Id == supplierId, ct);

    public void SetProductOriginalRowVersion(Product product, byte[] rowVersion) =>
        db.Entry(product).Property(p => p.RowVersion).OriginalValue = rowVersion;

    public void AddWarehouse(Warehouse warehouse) => db.Warehouses.Add(warehouse);

    public void AddProduct(Product product, ProductCost initialCost)
    {
        db.Products.Add(product);
        db.ProductCosts.Add(initialCost);
    }

    public void AddCustomer(Customer customer, CustomerCurrencyBalance iqdBalance, CustomerCurrencyBalance usdBalance)
    {
        db.Customers.Add(customer);
        db.CustomerCurrencyBalances.Add(iqdBalance);
        db.CustomerCurrencyBalances.Add(usdBalance);
    }

    public void AddSupplier(Supplier supplier, SupplierCurrencyBalance iqdBalance, SupplierCurrencyBalance usdBalance)
    {
        db.Suppliers.Add(supplier);
        db.SupplierCurrencyBalances.Add(iqdBalance);
        db.SupplierCurrencyBalances.Add(usdBalance);
    }

    public void AddStockMovement(StockMovement movement) => db.StockMovements.Add(movement);
    public void AddSalesInvoice(SalesInvoice invoice) => db.SalesInvoices.Add(invoice);
    public void AddPurchaseInvoice(PurchaseInvoice invoice) => db.PurchaseInvoices.Add(invoice);
    public void AddCustomerLedgerEntry(CustomerLedgerEntry entry) => db.CustomerLedgerEntries.Add(entry);
    public void AddSupplierLedgerEntry(SupplierLedgerEntry entry) => db.SupplierLedgerEntries.Add(entry);
    public void AddCostVarianceAudit(CostVarianceAudit audit) => db.CostVarianceAudits.Add(audit);
    public void AddStocktakeSession(StocktakeSession session) => db.StocktakeSessions.Add(session);

    public Task<int> SaveChangesAsync(CancellationToken ct = default) => db.SaveChangesAsync(ct);

    public async Task<bool> TrySaveChangesAsync(CancellationToken ct = default)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            return false;
        }
    }
}
