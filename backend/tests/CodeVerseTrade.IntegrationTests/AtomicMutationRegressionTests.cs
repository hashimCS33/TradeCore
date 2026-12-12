using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CodeVerseTrade.Application.Features.Inventory.Stocktake;
using CodeVerseTrade.Application.Features.Products;
using CodeVerseTrade.Application.Features.Products.CreateProduct;
using CodeVerseTrade.Application.Features.Purchases.CreatePurchaseInvoice;
using CodeVerseTrade.Application.Features.Sales.CreateSalesInvoice;
using CodeVerseTrade.Domain.Enums;
using CodeVerseTrade.Infrastructure.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CodeVerseTrade.IntegrationTests;

public sealed class AtomicMutationRegressionTests(TradeCoreWebFactory factory) : IClassFixture<TradeCoreWebFactory>
{
    [Fact]
    public async Task Archive_RejectsEachOutstandingCurrencyAndStock_AndAllowsClearedRecords()
    {
        var (client, csrf) = await factory.CreateAuthenticatedClientAsync(TradeCoreWebFactory.TenantAOwnerEmail);
        using var owner = client;
        var (product, customer, supplier) = await CreatePartiesAndProductAsync(owner, csrf);
        await PurchaseAsync(owner, csrf, product, supplier, 8m, CurrencyCode.USD);
        await SellAsync(owner, csrf, product, customer, 2m);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var customerUsd = await db.CustomerCurrencyBalances.IgnoreQueryFilters().SingleAsync(b => b.CustomerId == customer && b.CurrencyCode == CurrencyCode.USD);
        // An opposing credit must not cancel the IQD obligation for archive eligibility.
        customerUsd.Balance = -200m;
        await db.SaveChangesAsync();

        var customerArchive = await ArchiveAsync(owner, csrf, $"customers/{customer}");
        var supplierArchive = await ArchiveAsync(owner, csrf, $"suppliers/{supplier}");
        var productArchive = await ArchiveAsync(owner, csrf, $"products/{product}");
        Assert.True(customerArchive == HttpStatusCode.Conflict && supplierArchive == HttpStatusCode.Conflict
            && productArchive == HttpStatusCode.Conflict,
            $"Archive status customer/supplier/product: {customerArchive}/{supplierArchive}/{productArchive}.");
        Assert.True(await db.Customers.IgnoreQueryFilters().Where(x => x.Id == customer).Select(x => x.IsActive).SingleAsync());
        Assert.True(await db.Suppliers.IgnoreQueryFilters().Where(x => x.Id == supplier).Select(x => x.IsActive).SingleAsync());
        Assert.False(await db.Products.IgnoreQueryFilters().Where(x => x.Id == product).Select(x => x.IsArchived).SingleAsync());

        var customerIqd = await db.CustomerCurrencyBalances.IgnoreQueryFilters().SingleAsync(b => b.CustomerId == customer && b.CurrencyCode == CurrencyCode.IQD);
        var supplierUsd = await db.SupplierCurrencyBalances.IgnoreQueryFilters().SingleAsync(b => b.SupplierId == supplier && b.CurrencyCode == CurrencyCode.USD);
        customerIqd.Balance = 0m;
        supplierUsd.Balance = 0m;
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Conflict, await ArchiveAsync(owner, csrf, $"customers/{customer}"));

        customerUsd.Balance = 0m;
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Created, await AdjustAsync(owner, csrf, product, "AdjustmentOut", 6m));
        Assert.Equal(HttpStatusCode.NoContent, await ArchiveAsync(owner, csrf, $"customers/{customer}"));
        Assert.Equal(HttpStatusCode.NoContent, await ArchiveAsync(owner, csrf, $"suppliers/{supplier}"));
        Assert.Equal(HttpStatusCode.NoContent, await ArchiveAsync(owner, csrf, $"products/{product}"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ApproveStocktake_RejectsChangedStockEvenIfQuantityReturnsToOriginal(bool restoreQuantity)
    {
        var (client, csrf) = await factory.CreateAuthenticatedClientAsync(TradeCoreWebFactory.TenantAOwnerEmail);
        using var owner = client;
        var (product, _, supplier) = await CreatePartiesAndProductAsync(owner, csrf);
        await PurchaseAsync(owner, csrf, product, supplier, 5m, CurrencyCode.IQD);
        var stocktake = await PostAsync<StocktakeSessionDto>(owner, csrf, "inventory/stocktakes",
            new SubmitStocktakeCommand(factory.TenantAWh1Id, [new StocktakeCountItem(product, 9m)]), HttpStatusCode.Created);

        Assert.Equal(HttpStatusCode.Created, await AdjustAsync(owner, csrf, product, "AdjustmentIn", 1m));
        if (restoreQuantity)
            Assert.Equal(HttpStatusCode.Created, await AdjustAsync(owner, csrf, product, "AdjustmentOut", 1m));

        using var response = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf,
            $"/api/v1/inventory/stocktakes/{stocktake.Id}/approve", null, NewKey());
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(restoreQuantity ? 5m : 6m, await StockAsync(db, product));
        var stored = await db.StocktakeSessions.IgnoreQueryFilters().Include(x => x.Lines).SingleAsync(x => x.Id == stocktake.Id);
        Assert.Equal(StocktakeStatus.PendingReview, stored.Status);
        Assert.Equal(5m, Assert.Single(stored.Lines).BookQuantity);
        Assert.False(await db.StockMovements.IgnoreQueryFilters().AnyAsync(x => x.RelatedEntityId == stocktake.Id));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ApproveStocktake_NewMissingBalanceIsValidButLegacyCountRequiresRecount(bool legacy)
    {
        var (client, csrf) = await factory.CreateAuthenticatedClientAsync(TradeCoreWebFactory.TenantAOwnerEmail);
        using var owner = client;
        var (product, _, _) = await CreatePartiesAndProductAsync(owner, csrf);
        var stocktake = await PostAsync<StocktakeSessionDto>(owner, csrf, "inventory/stocktakes",
            new SubmitStocktakeCommand(factory.TenantAWh1Id, [new StocktakeCountItem(product, 3m)]), HttpStatusCode.Created);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (legacy)
        {
            var line = await db.StocktakeLines.IgnoreQueryFilters().SingleAsync(x => x.StocktakeSessionId == stocktake.Id);
            Assert.Empty(line.BookRowVersion!);
            line.BookRowVersion = null;
            await db.SaveChangesAsync();
        }

        using var response = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf,
            $"/api/v1/inventory/stocktakes/{stocktake.Id}/approve", null, NewKey());
        Assert.Equal(legacy ? HttpStatusCode.Conflict : HttpStatusCode.OK, response.StatusCode);
        var stock = await db.StockBalances.IgnoreQueryFilters().Where(x => x.ProductId == product).SumAsync(x => x.Quantity);
        Assert.Equal(legacy ? 0m : 3m, stock);
        var status = await db.StocktakeSessions.IgnoreQueryFilters().Where(x => x.Id == stocktake.Id).Select(x => x.Status).SingleAsync();
        Assert.Equal(legacy ? StocktakeStatus.PendingReview : StocktakeStatus.Approved, status);
    }

    [Fact]
    public async Task SubmitStocktake_RejectsAStaleCountSheetBeforeCreatingASession()
    {
        var (client, csrf) = await factory.CreateAuthenticatedClientAsync(TradeCoreWebFactory.TenantAOwnerEmail);
        using var owner = client;
        var (product, _, supplier) = await CreatePartiesAndProductAsync(owner, csrf);
        await PurchaseAsync(owner, csrf, product, supplier, 5m, CurrencyCode.IQD);
        var catalog = (await owner.GetFromJsonAsync<ProductCatalogItemDto[]>("/api/v1/products", TradeCoreWebFactory.JsonOptions))!;
        var sheet = Assert.Single(catalog, item => item.Id == product);
        var countedVersion = sheet.WarehouseStockVersions![factory.TenantAWh1Id];
        Assert.Equal(5m, sheet.WarehouseStock[factory.TenantAWh1Id]);

        Assert.Equal(HttpStatusCode.Created, await AdjustAsync(owner, csrf, product, "AdjustmentIn", 1m));
        Assert.Equal(HttpStatusCode.Created, await AdjustAsync(owner, csrf, product, "AdjustmentOut", 1m));
        using var response = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/inventory/stocktakes",
            new { warehouseId = factory.TenantAWh1Id, items = new[] { new { productId = product, countedQuantity = 9m, bookRowVersion = countedVersion } } });
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(5m, await StockAsync(db, product));
        Assert.False(await db.StocktakeLines.IgnoreQueryFilters().AnyAsync(x => x.ProductId == product));
    }

    [Fact]
    public async Task ArchiveAndStockIn_WhenConcurrent_CannotLeaveAnArchivedProductWithStock()
    {
        var (ownerClient, csrf) = await factory.CreateAuthenticatedClientAsync(TradeCoreWebFactory.TenantAOwnerEmail);
        using var owner = ownerClient;
        var (peerClient, peerCsrf) = await factory.CreateAuthenticatedClientAsync(TradeCoreWebFactory.TenantAOwnerEmail);
        using var peer = peerClient;
        var (product, _, _) = await CreatePartiesAndProductAsync(owner, csrf);

        await using var gate = new SqlConnection(factory.ConnectionString);
        await gate.OpenAsync();
        await using var tx = (SqlTransaction)await gate.BeginTransactionAsync();
        using var hold = new SqlCommand("""
            SELECT [Id] FROM [Products] WITH (UPDLOCK, ROWLOCK)
            WHERE [TenantId] = @tenant AND [Id] = @product
            """, gate, tx);
        hold.Parameters.AddWithValue("@tenant", factory.TenantAId);
        hold.Parameters.AddWithValue("@product", product);
        Assert.Equal(product, await hold.ExecuteScalarAsync());

        var archive = ArchiveAsync(owner, csrf, $"products/{product}");
        var adjust = AdjustAsync(peer, peerCsrf, product, "AdjustmentIn", 3m);
        try
        {
            await WaitForTwoBlockedRequestsAsync(gate.ServerProcessId);
        }
        finally
        {
            await tx.RollbackAsync();
        }

        var archiveStatus = await archive;
        var adjustStatus = await adjust;
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var archived = await db.Products.IgnoreQueryFilters().Where(x => x.Id == product).Select(x => x.IsArchived).SingleAsync();
        var stock = await db.StockBalances.IgnoreQueryFilters().Where(x => x.ProductId == product).SumAsync(x => x.Quantity);
        if (archiveStatus == HttpStatusCode.NoContent)
        {
            Assert.Equal(HttpStatusCode.NotFound, adjustStatus);
            Assert.True(archived);
            Assert.Equal(0m, stock);
        }
        else
        {
            Assert.Equal(HttpStatusCode.Conflict, archiveStatus);
            Assert.Equal(HttpStatusCode.Created, adjustStatus);
            Assert.False(archived);
            Assert.Equal(3m, stock);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Reversal_DistinctKeysAndOverlappingRequests_ApplyInventoryAndLedgerOnlyOnce(bool saleReturn)
    {
        var (client, csrf) = await factory.CreateAuthenticatedClientAsync(TradeCoreWebFactory.TenantAOwnerEmail);
        using var owner = client;
        var (peerClient, peerCsrf) = await factory.CreateAuthenticatedClientAsync(saleReturn
            ? TradeCoreWebFactory.TenantAManagerEmail : TradeCoreWebFactory.TenantAOwnerEmail);
        using var peer = peerClient;
        var (product, customer, supplier) = await CreatePartiesAndProductAsync(owner, csrf);
        // More stock than the void quantity: stock sufficiency alone cannot stop a duplicate void.
        await PurchaseAsync(owner, csrf, product, supplier, 20m, CurrencyCode.IQD);
        var invoiceId = saleReturn
            ? (await SellAsync(owner, csrf, product, customer, 3m)).Id
            : (await PurchaseAsync(owner, csrf, product, supplier, 4m, CurrencyCode.IQD)).Id;
        var path = saleReturn ? $"sales-invoices/{invoiceId}/return" : $"purchase-invoices/{invoiceId}/void";
        if (saleReturn)
        {
            var (clerkClient, clerkCsrf) = await factory.CreateAuthenticatedClientAsync(TradeCoreWebFactory.TenantAClerkEmail);
            using var clerk = clerkClient;
            using var denied = await TradeCoreWebFactory.PostAuthorizedAsync(clerk, clerkCsrf, $"/api/v1/{path}", null, NewKey());
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        }
        var firstKey = NewKey();
        var secondKey = NewKey();

        await using var gate = new SqlConnection(factory.ConnectionString);
        await gate.OpenAsync();
        await using var tx = (SqlTransaction)await gate.BeginTransactionAsync();
        using var hold = new SqlCommand("""
            SELECT [Quantity] FROM [StockBalances] WITH (UPDLOCK, ROWLOCK)
            WHERE [TenantId] = @tenant AND [ProductId] = @product AND [WarehouseId] = @warehouse
            """, gate, tx);
        hold.Parameters.AddWithValue("@tenant", factory.TenantAId);
        hold.Parameters.AddWithValue("@product", product);
        hold.Parameters.AddWithValue("@warehouse", factory.TenantAWh1Id);
        Assert.Equal(saleReturn ? 17m : 24m, Assert.IsType<decimal>(await hold.ExecuteScalarAsync()));

        var first = TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, $"/api/v1/{path}", null, firstKey);
        var second = TradeCoreWebFactory.PostAuthorizedAsync(peer, peerCsrf, $"/api/v1/{path}", null, secondKey);
        try
        {
            await WaitForTwoBlockedRequestsAsync(gate.ServerProcessId);
        }
        finally
        {
            await tx.RollbackAsync();
        }

        using var firstResponse = await first;
        using var secondResponse = await second;
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var movement = saleReturn ? MovementType.SalesReturnIn : MovementType.PurchaseVoidOut;
        var effects = await db.StockMovements.IgnoreQueryFilters()
            .Where(x => x.RelatedEntityId == invoiceId && x.Type == movement).ToListAsync();
        var balance = saleReturn
            ? await db.CustomerCurrencyBalances.IgnoreQueryFilters()
                .Where(x => x.CustomerId == customer && x.CurrencyCode == CurrencyCode.IQD).Select(x => x.Balance).SingleAsync()
            : await db.SupplierCurrencyBalances.IgnoreQueryFilters()
                .Where(x => x.SupplierId == supplier && x.CurrencyCode == CurrencyCode.IQD).Select(x => x.Balance).SingleAsync();
        var stock = await StockAsync(db, product);
        var retryKeys = new[] { firstKey, secondKey };
        var ledgerCount = saleReturn
            ? await db.CustomerLedgerEntries.IgnoreQueryFilters().CountAsync(x => x.CustomerId == customer && retryKeys.Contains(x.IdempotencyKey))
            : await db.SupplierLedgerEntries.IgnoreQueryFilters().CountAsync(x => x.SupplierId == supplier && retryKeys.Contains(x.IdempotencyKey));

        Assert.True(firstResponse.StatusCode == HttpStatusCode.OK && secondResponse.StatusCode == HttpStatusCode.Conflict
            || secondResponse.StatusCode == HttpStatusCode.OK && firstResponse.StatusCode == HttpStatusCode.Conflict,
            $"Expected one success and one conflict; got {firstResponse.StatusCode}/{secondResponse.StatusCode}. SQL stock={stock}, balance={balance}, movements={effects.Count}, ledger={ledgerCount}.");
        Assert.Equal(20m, stock);
        Assert.Equal(saleReturn ? 0m : 200m, balance);
        Assert.Equal(saleReturn ? 3m : 4m, Assert.Single(effects).Quantity);
        Assert.Equal(1, ledgerCount);
        if (saleReturn)
            Assert.True(await db.SalesInvoices.IgnoreQueryFilters().Where(x => x.Id == invoiceId).Select(x => x.IsReturned).SingleAsync());
        else
            Assert.Equal(PurchaseStatus.Voided, await db.PurchaseInvoices.IgnoreQueryFilters()
                .Where(x => x.Id == invoiceId).Select(x => x.Status).SingleAsync());
    }

    [Fact]
    public async Task SubmitStocktake_RejectsArchivedProduct_WithNotFound()
    {
        var (client, csrf) = await factory.CreateAuthenticatedClientAsync(TradeCoreWebFactory.TenantAOwnerEmail);
        using var owner = client;
        var (product, _, _) = await CreatePartiesAndProductAsync(owner, csrf);
        Assert.Equal(HttpStatusCode.NoContent, await ArchiveAsync(owner, csrf, $"products/{product}"));

        using var response = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/inventory/stocktakes",
            new SubmitStocktakeCommand(factory.TenantAWh1Id, [new StocktakeCountItem(product, 1m)]));
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task VoidPurchase_RejectsPartiallySoldEvenWhenRemainingStockEqualsPurchaseQuantity()
    {
        var (client, csrf) = await factory.CreateAuthenticatedClientAsync(TradeCoreWebFactory.TenantAOwnerEmail);
        using var owner = client;
        var (product, customer, supplier) = await CreatePartiesAndProductAsync(owner, csrf);
        var purchase = await PurchaseAsync(owner, csrf, product, supplier, 5m, CurrencyCode.IQD);
        // Sale marks purchase as PartiallySold; then stock is restored to 5 via adjustment.
        await SellAsync(owner, csrf, product, customer, 2m);
        Assert.Equal(HttpStatusCode.Created, await AdjustAsync(owner, csrf, product, "AdjustmentIn", 2m));

        using var voidRes = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf,
            $"/api/v1/purchase-invoices/{purchase.Id}/void", null, NewKey());
        Assert.Equal(HttpStatusCode.Conflict, voidRes.StatusCode);

        // Purchase Return (Credit Note) must still succeed once with confirmed face-value amount.
        using var retRes = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf,
            $"/api/v1/purchase-invoices/{purchase.Id}/return",
            new { confirmedCreditNoteAmount = purchase.TotalAmount }, NewKey());
        Assert.Equal(HttpStatusCode.OK, retRes.StatusCode);
    }

    [Fact]
    public async Task ConcurrentPurchaseReturn_DistinctKeys_AppliesCreditNoteOnlyOnce()
    {
        var (client, csrf) = await factory.CreateAuthenticatedClientAsync(TradeCoreWebFactory.TenantAOwnerEmail);
        using var owner = client;
        var (peerClient, peerCsrf) = await factory.CreateAuthenticatedClientAsync(TradeCoreWebFactory.TenantAOwnerEmail);
        using var peer = peerClient;
        var (product, _, supplier) = await CreatePartiesAndProductAsync(owner, csrf);
        await PurchaseAsync(owner, csrf, product, supplier, 10m, CurrencyCode.IQD);
        var purchase = await PurchaseAsync(owner, csrf, product, supplier, 4m, CurrencyCode.IQD);
        var firstKey = NewKey();
        var secondKey = NewKey();

        await using var gate = new SqlConnection(factory.ConnectionString);
        await gate.OpenAsync();
        await using var tx = (SqlTransaction)await gate.BeginTransactionAsync();
        using var hold = new SqlCommand("""
            SELECT [Quantity] FROM [StockBalances] WITH (UPDLOCK, ROWLOCK)
            WHERE [TenantId] = @tenant AND [ProductId] = @product AND [WarehouseId] = @warehouse
            """, gate, tx);
        hold.Parameters.AddWithValue("@tenant", factory.TenantAId);
        hold.Parameters.AddWithValue("@product", product);
        hold.Parameters.AddWithValue("@warehouse", factory.TenantAWh1Id);
        Assert.Equal(14m, Assert.IsType<decimal>(await hold.ExecuteScalarAsync()));

        var body = new
        {
            confirmedCreditNoteAmount = purchase.TotalAmount,
            returnedLines = new[] { new { productId = product, returnedQuantity = 4m } }
        };
        var first = TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, $"/api/v1/purchase-invoices/{purchase.Id}/return", body, firstKey);
        var second = TradeCoreWebFactory.PostAuthorizedAsync(peer, peerCsrf, $"/api/v1/purchase-invoices/{purchase.Id}/return", body, secondKey);
        try
        {
            await WaitForTwoBlockedRequestsAsync(gate.ServerProcessId);
        }
        finally
        {
            await tx.RollbackAsync();
        }

        using var r1 = await first;
        using var r2 = await second;
        Assert.True(r1.StatusCode == HttpStatusCode.OK && r2.StatusCode == HttpStatusCode.Conflict
            || r2.StatusCode == HttpStatusCode.OK && r1.StatusCode == HttpStatusCode.Conflict,
            $"Expected one OK and one Conflict; got {r1.StatusCode}/{r2.StatusCode}.");

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(10m, await StockAsync(db, product));
        Assert.Equal(PurchaseStatus.CreditNoteIssued, await db.PurchaseInvoices.IgnoreQueryFilters()
            .Where(x => x.Id == purchase.Id).Select(x => x.Status).SingleAsync());
        var retMovements = await db.StockMovements.IgnoreQueryFilters()
            .Where(x => x.RelatedEntityId == purchase.Id && x.Type == MovementType.PurchaseReturnOut).ToListAsync();
        Assert.Single(retMovements);
    }

    private async Task WaitForTwoBlockedRequestsAsync(int gateSpid)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var probe = new SqlConnection(factory.ConnectionString);
        await probe.OpenAsync(timeout.Token);
        using var command = new SqlCommand("""
            WITH WaitChain AS (
                SELECT session_id FROM sys.dm_exec_requests WHERE blocking_session_id = @gate
                UNION ALL
                SELECT request.session_id FROM sys.dm_exec_requests AS request
                INNER JOIN WaitChain AS parent ON request.blocking_session_id = parent.session_id
            )
            SELECT COUNT(*) FROM WaitChain
            """, probe);
        command.Parameters.AddWithValue("@gate", gateSpid);
        while ((int)(await command.ExecuteScalarAsync(timeout.Token))! < 2)
            await Task.Delay(20, timeout.Token);
    }

    private Task<decimal> StockAsync(AppDbContext db, Guid product) =>
        db.StockBalances.IgnoreQueryFilters().Where(x => x.ProductId == product && x.WarehouseId == factory.TenantAWh1Id)
            .Select(x => x.Quantity).SingleAsync();

    [Fact]
    public async Task PurchaseVoid_WhenRoundedMwacWouldHaveDriftedNegative_RestoresExactPreReceiptMwac()
    {
        var (client, csrf) = await factory.CreateAuthenticatedClientAsync(TradeCoreWebFactory.TenantAOwnerEmail);
        using var owner = client;
        var (product, _, supplier) = await CreatePartiesAndProductAsync(owner, csrf, CurrencyCode.USD);
        Assert.Equal(HttpStatusCode.Created, await AdjustAsync(owner, csrf, product, "AdjustmentIn", 1m));
        var purchase = await PurchaseAsync(owner, csrf, product, supplier, 5m, CurrencyCode.USD, 0.01m);

        using var result = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf,
            $"/api/v1/purchase-invoices/{purchase.Id}/void", null, NewKey());
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(1m, await StockAsync(db, product));
        Assert.Equal(0m, await db.ProductCosts.IgnoreQueryFilters()
            .Where(x => x.ProductId == product).Select(x => x.AverageUnitCost).SingleAsync());
        Assert.Equal(0m, await db.SupplierCurrencyBalances.IgnoreQueryFilters()
            .Where(x => x.SupplierId == supplier && x.CurrencyCode == CurrencyCode.USD)
            .Select(x => x.Balance).SingleAsync());
        Assert.Single(await db.StockMovements.IgnoreQueryFilters()
            .Where(x => x.RelatedEntityId == purchase.Id && x.Type == MovementType.PurchaseVoidOut).ToListAsync());
    }

    private async Task<(Guid Product, Guid Customer, Guid Supplier)> CreatePartiesAndProductAsync(
        HttpClient client, string csrf, CurrencyCode costCurrency = CurrencyCode.IQD)
    {
        var suffix = NewKey()[..12];
        var product = await PostAsync<ProductDto>(client, csrf, "products",
            new CreateProductCommand($"QA-{suffix}", null, $"QA product {suffix}", "box", 100m, 1m, 0m, costCurrency),
            HttpStatusCode.Created);
        var customer = await PostAsync<JsonElement>(client, csrf, "customers",
            new { name = $"QA customer {suffix}", city = "Baghdad", iqdCreditLimit = 100000m, usdCreditLimit = 10000m },
            HttpStatusCode.Created);
        var supplier = await PostAsync<JsonElement>(client, csrf, "suppliers", new { name = $"QA supplier {suffix}", contact = "test" }, HttpStatusCode.Created);
        return (product.Id, customer.GetProperty("id").GetGuid(), supplier.GetProperty("id").GetGuid());
    }

    private Task<PurchaseInvoiceDto> PurchaseAsync(
        HttpClient client, string csrf, Guid product, Guid supplier, decimal quantity, CurrencyCode currency, decimal unitCost = 10m) =>
        PostAsync<PurchaseInvoiceDto>(client, csrf, "purchase-invoices",
            new
            {
                supplierId = supplier, warehouseId = factory.TenantAWh1Id, currencyCode = currency,
                invoiceExchangeRate = currency == CurrencyCode.USD ? 1500m : 1m, paidAmount = 0m,
                lines = new[] { new { productId = product, quantity, unitCost } }
            }, HttpStatusCode.Created);

    private Task<SalesInvoiceDto> SellAsync(HttpClient client, string csrf, Guid product, Guid customer, decimal quantity) =>
        PostAsync<SalesInvoiceDto>(client, csrf, "sales-invoices",
            new
            {
                customerId = customer, warehouseId = factory.TenantAWh1Id, currencyCode = CurrencyCode.IQD, paidAmount = 0m,
                lines = new[] { new SalesLineRequest(product, quantity) }
            }, HttpStatusCode.Created);

    private async Task<HttpStatusCode> AdjustAsync(HttpClient client, string csrf, Guid product, string type, decimal quantity)
    {
        using var response = await TradeCoreWebFactory.PostAuthorizedAsync(client, csrf, "/api/v1/inventory/adjustments",
            new { productId = product, warehouseId = factory.TenantAWh1Id, adjustmentType = type, quantity, reasonCode = "QA", notes = "QA stock movement" }, NewKey());
        return response.StatusCode;
    }

    private static async Task<HttpStatusCode> ArchiveAsync(HttpClient client, string csrf, string resource)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, $"/api/v1/{resource}");
        request.Headers.Add("X-CSRF-TOKEN", csrf);
        using var response = await client.SendAsync(request);
        return response.StatusCode;
    }

    private static async Task<T> PostAsync<T>(HttpClient client, string csrf, string path, object body, HttpStatusCode expected)
    {
        using var response = await TradeCoreWebFactory.PostAuthorizedAsync(client, csrf, $"/api/v1/{path}", body, NewKey());
        Assert.True(expected == response.StatusCode, $"{path}: {response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(TradeCoreWebFactory.JsonOptions))!;
    }

    private static string NewKey() => Guid.NewGuid().ToString("N");
}
