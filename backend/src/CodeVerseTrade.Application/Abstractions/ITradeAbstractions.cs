using CodeVerseTrade.Domain.Common;
using CodeVerseTrade.Domain.Entities;
using CodeVerseTrade.Domain.Enums;

namespace CodeVerseTrade.Application.Abstractions;

public interface ITenantContext
{
    Guid TenantId { get; }
    bool IsAuthenticated { get; }
    bool IsTenantActive { get; }
}

public interface ICurrentUser
{
    Guid UserId { get; }
    string Email { get; }
    string FullName { get; }
    string Role { get; }
    bool IsAuthenticated { get; }
    bool IsInRole(string role);
}

public interface ITimeProvider
{
    DateTime UtcNow { get; }
}

/// <summary>
/// Clean, persistence-agnostic database abstraction for Application vertical slices.
/// Application project has ZERO EF Core or SQL NuGet references.
/// </summary>
public interface ITradeStore
{
    // Read queries (always AsNoTracking in Infrastructure)
    Task<Tenant?> GetTenantAsync(Guid tenantId, CancellationToken ct = default);
    Task<IReadOnlyList<Warehouse>> ListWarehousesAsync(CancellationToken ct = default);
    Task<Warehouse?> GetWarehouseAsync(Guid warehouseId, CancellationToken ct = default);
    Task<Warehouse?> GetWarehouseByNameAsync(string name, CancellationToken ct = default);
    Task<bool> HasPositiveWarehouseStockAsync(Guid warehouseId, CancellationToken ct = default);

    Task<IReadOnlyList<Product>> ListProductsAsync(CancellationToken ct = default);
    Task<Product?> GetProductByIdAsync(Guid productId, CancellationToken ct = default);
    Task<Product?> GetProductBySkuAsync(string sku, CancellationToken ct = default);
    Task<Product?> GetProductByBarcodeAsync(string barcode, CancellationToken ct = default);
    Task<IReadOnlyList<ProductCost>> ListProductCostsAsync(CancellationToken ct = default);
    Task<IReadOnlyList<StockBalance>> ListStockBalancesAsync(CancellationToken ct = default);
    Task<IReadOnlyList<StockMovement>> ListRecentMovementsAsync(int take, CancellationToken ct = default);

    Task<IReadOnlyList<Customer>> ListCustomersAsync(CancellationToken ct = default);
    Task<Customer?> GetCustomerByIdAsync(Guid customerId, CancellationToken ct = default);
    Task<IReadOnlyList<CustomerCurrencyBalance>> ListCustomerBalancesAsync(CancellationToken ct = default);
    Task<IReadOnlyList<CustomerLedgerEntry>> ListCustomerLedgerAsync(Guid customerId, CurrencyCode currency, CancellationToken ct = default);
    Task<IReadOnlyList<CustomerLedgerEntry>> ListAllCustomerLedgerAsync(CurrencyCode currency, CancellationToken ct = default);

    Task<IReadOnlyList<Supplier>> ListSuppliersAsync(CancellationToken ct = default);
    Task<Supplier?> GetSupplierByIdAsync(Guid supplierId, CancellationToken ct = default);
    Task<IReadOnlyList<SupplierCurrencyBalance>> ListSupplierBalancesAsync(CancellationToken ct = default);

    Task<IReadOnlyList<SalesInvoice>> ListSalesInvoicesAsync(CancellationToken ct = default);
    Task<(IReadOnlyList<SalesInvoice> Items, int TotalCount)> ListSalesInvoicesPagedAsync(int page, int pageSize, CancellationToken ct = default);
    Task<SalesInvoice?> GetSalesInvoiceWithLinesAsync(Guid invoiceId, CancellationToken ct = default);

    Task<IReadOnlyList<PurchaseInvoice>> ListPurchaseInvoicesAsync(CancellationToken ct = default);
    Task<(IReadOnlyList<PurchaseInvoice> Items, int TotalCount)> ListPurchaseInvoicesPagedAsync(int page, int pageSize, CancellationToken ct = default);
    Task<PurchaseInvoice?> GetPurchaseInvoiceWithLinesAsync(Guid purchaseId, CancellationToken ct = default);
    Task<bool> HasSubsequentStockOutAsync(Guid productId, DateTime afterUtc, CancellationToken ct = default);
    Task MarkUnallocatedPurchasesAsPartiallySoldAsync(IReadOnlyCollection<Guid> productIds, DateTime saleUtc, CancellationToken ct = default);

    Task<IReadOnlyList<StocktakeSession>> ListStocktakesAsync(CancellationToken ct = default);

    // SQL-side aggregate read queries (Phase 6)
    Task<DashboardAggregates> GetDashboardAggregatesAsync(CancellationToken ct = default);
    Task<IReadOnlyList<DailySalesAggregate>> GetWeeklySalesAsync(DateTime weekStartUtc, CancellationToken ct = default);
    Task<IReadOnlyList<WarehouseValuationAggregate>> GetWarehouseValuationsAsync(CancellationToken ct = default);
    Task<IReadOnlyList<SalesProfitAggregate>> GetSalesProfitAggregatesAsync(
        DateTime? fromUtc = null,
        DateTime? toUtcExclusive = null,
        CancellationToken ct = default);
    Task<IReadOnlyList<CustomerLedgerEntry>> ListOpenCustomerDebitEntriesAsync(CurrencyCode currency, CancellationToken ct = default);

    // Transactional row-locked operations (UPDLOCK, ROWLOCK in global deterministic order)
    Task<Customer?> LockCustomerAsync(Guid customerId, CancellationToken ct = default);
    Task<Supplier?> LockSupplierAsync(Guid supplierId, CancellationToken ct = default);
    Task<Product?> LockProductAsync(Guid productId, CancellationToken ct = default);
    Task<SalesInvoice?> LockSalesInvoiceWithLinesAsync(Guid invoiceId, CancellationToken ct = default);
    Task<PurchaseInvoice?> LockPurchaseInvoiceWithLinesAsync(Guid purchaseId, CancellationToken ct = default);
    Task<StocktakeSession?> LockStocktakeWithLinesAsync(Guid sessionId, CancellationToken ct = default);
    Task<StockBalance?> FindAndLockStockBalanceAsync(Guid productId, Guid warehouseId, CancellationToken ct = default);
    Task<bool> HasNonzeroCustomerBalanceAsync(Guid customerId, CancellationToken ct = default);
    Task<bool> HasNonzeroSupplierBalanceAsync(Guid supplierId, CancellationToken ct = default);
    Task<bool> HasPositiveProductStockAsync(Guid productId, CancellationToken ct = default);
    Task<StockBalance> EnsureAndLockStockBalanceAsync(Guid productId, Guid warehouseId, CancellationToken ct = default);
    Task<ProductCost> LockProductCostAsync(Guid productId, CancellationToken ct = default);
    Task<decimal> GetTotalTenantProductStockLockedAsync(Guid productId, CancellationToken ct = default);
    Task<byte[]> GetLatestStockBalanceVersionAsync(Guid productId, CancellationToken ct = default);
    Task<CustomerCurrencyBalance> LockCustomerBalanceAsync(Guid customerId, CurrencyCode currency, CancellationToken ct = default);
    Task<SupplierCurrencyBalance> LockSupplierBalanceAsync(Guid supplierId, CurrencyCode currency, CancellationToken ct = default);

    // Tracked entities for CRUD / soft-archive mutations
    Task<Product?> GetProductForUpdateAsync(Guid productId, CancellationToken ct = default);
    Task<Warehouse?> GetWarehouseForUpdateAsync(Guid warehouseId, CancellationToken ct = default);
    Task<Customer?> GetCustomerForUpdateAsync(Guid customerId, CancellationToken ct = default);
    Task<Supplier?> GetSupplierForUpdateAsync(Guid supplierId, CancellationToken ct = default);
    void SetProductOriginalRowVersion(Product product, byte[] rowVersion);

    // Mutations
    void AddWarehouse(Warehouse warehouse);
    void AddProduct(Product product, ProductCost initialCost);
    void AddCustomer(Customer customer, CustomerCurrencyBalance iqdBalance, CustomerCurrencyBalance usdBalance);
    void AddSupplier(Supplier supplier, SupplierCurrencyBalance iqdBalance, SupplierCurrencyBalance usdBalance);
    void AddStockMovement(StockMovement movement);
    void AddSalesInvoice(SalesInvoice invoice);
    void AddPurchaseInvoice(PurchaseInvoice invoice);
    void AddCustomerLedgerEntry(CustomerLedgerEntry entry);
    void AddSupplierLedgerEntry(SupplierLedgerEntry entry);
    void AddCostVarianceAudit(CostVarianceAudit audit);
    void AddStocktakeSession(StocktakeSession session);

    Task<int> SaveChangesAsync(CancellationToken ct = default);
    Task<bool> TrySaveChangesAsync(CancellationToken ct = default);
}

public interface ITransactionRunner
{
    /// <summary>
    /// Executes an atomic ReadCommitted SQL Server transaction with bounded retry
    /// (up to 3 attempts with jitter) on deadlock (1205) and unique-insert races (2601/2627).
    /// </summary>
    Task<Result<T>> ExecuteAsync<T>(
        Func<CancellationToken, Task<Result<T>>> action,
        CancellationToken ct = default);
}

public sealed record DashboardAggregates(
    decimal TotalSalesIqd,
    decimal TotalSalesUsd,
    decimal TotalReceivablesIqd,
    decimal TotalReceivablesUsd,
    decimal TotalPayablesIqd,
    decimal TotalPayablesUsd,
    int LowStockCount,
    int ProductCount,
    int WarehouseCount);

public sealed record DailySalesAggregate(int Day, decimal TotalIqd, decimal TotalUsd);

public sealed record WarehouseValuationAggregate(
    Guid WarehouseId,
    string WarehouseName,
    decimal TotalQuantity,
    decimal ValuationIqd,
    decimal ValuationUsd);

public sealed record SalesProfitAggregate(
    CurrencyCode CurrencyCode,
    int TotalInvoiceCount,
    decimal GrossSales,
    decimal ReturnsTotal,
    decimal NetSales,
    decimal NetCogs);

public sealed record IdempotencyReplay(int StatusCode, string ResponseBodyJson);

public interface IIdempotencyStore
{
    string ComputeRequestHash(object payload);

    Task<(IdempotencyReplay? Replay, bool HashMismatch)> TryGetReplayAsync(
        string operationName,
        string idempotencyKey,
        string requestHash,
        CancellationToken ct = default);

    Task SaveRecordInCurrentTransactionAsync(
        string operationName,
        string idempotencyKey,
        string requestHash,
        int statusCode,
        string responseBodyJson,
        CancellationToken ct = default);
}

public sealed record AuthUserDto(
    Guid UserId,
    Guid TenantId,
    string Email,
    string FullName,
    string Role);

public interface IAuthService
{
    Task<Result<AuthUserDto>> LoginAsync(string email, string password, CancellationToken ct = default);
    Task<Result> LogoutAsync(CancellationToken ct = default);
    Task<Result<AuthUserDto>> GetCurrentUserAsync(CancellationToken ct = default);
    Task<Result> DeactivateUserAsync(Guid tenantId, Guid targetUserId, CancellationToken ct = default);
}
