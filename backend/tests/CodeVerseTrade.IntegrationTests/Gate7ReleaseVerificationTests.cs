using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using CodeVerseTrade.Application.Features.Purchases;
using CodeVerseTrade.Application.Features.Sales;
using CodeVerseTrade.Application.Features.Sales.CreateSalesInvoice;
using CodeVerseTrade.Domain.Common;
using CodeVerseTrade.Domain.Entities;
using CodeVerseTrade.Domain.Enums;
using CodeVerseTrade.Infrastructure.Data;
using CodeVerseTrade.Infrastructure.Identity;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;

namespace CodeVerseTrade.IntegrationTests;

public sealed class Gate7LargeDatasetFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public string DatabaseName { get; } = $"CodeVerseTrade_Gate7_{Guid.NewGuid():N}";
    public string ConnectionString =>
        $"Server=(localdb)\\MSSQLLocalDB;Database={DatabaseName};Trusted_Connection=True;TrustServerCertificate=True;MultipleActiveResultSets=True";

    public Guid TenantAId { get; } = Guid.NewGuid();
    public Guid TenantBId { get; } = Guid.NewGuid();
    public List<Guid> TenantAWhIds { get; } = [];
    public List<Guid> TenantAProdIds { get; } = [];
    public List<Guid> TenantACustIds { get; } = [];
    public List<Guid> TenantASupIds { get; } = [];
    public HashSet<Guid> TenantASaleIds { get; } = [];

    // TEST-ONLY credentials
    public const string TenantAEmail = "gate7-a@tradecore.test";
    public const string TenantBEmail = "gate7-b@tradecore.test";
    public const string TestPass = "TradeCore!Test123";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:DefaultConnection", ConnectionString);
        builder.UseSetting("AutoSeedDemoData", "false");
    }

    public async Task InitializeAsync()
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.MigrateAsync();

        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        await DevDataSeeder.SeedRolesAsync(roleManager);

        var baseTime = DateTime.UtcNow.AddDays(-90);
        db.Tenants.AddRange(
            new Tenant { Id = TenantAId, Name = "Gate7 Large Wholesale A", IsActive = true, CreatedAtUtc = baseTime },
            new Tenant { Id = TenantBId, Name = "Gate7 Isolation Peer B", IsActive = true, CreatedAtUtc = baseTime });
        await db.SaveChangesAsync();

        var ownerA = new ApplicationUser
        {
            Id = Guid.NewGuid(), TenantId = TenantAId, UserName = TenantAEmail, Email = TenantAEmail,
            EmailConfirmed = true, FullName = "Gate7 Owner A", IsActive = true, CreatedAtUtc = baseTime
        };
        await userManager.CreateAsync(ownerA, TestPass);
        await userManager.AddToRoleAsync(ownerA, TradeRoles.Owner);

        var ownerB = new ApplicationUser
        {
            Id = Guid.NewGuid(), TenantId = TenantBId, UserName = TenantBEmail, Email = TenantBEmail,
            EmailConfirmed = true, FullName = "Gate7 Owner B", IsActive = true, CreatedAtUtc = baseTime
        };
        await userManager.CreateAsync(ownerB, TestPass);
        await userManager.AddToRoleAsync(ownerB, TradeRoles.Owner);

        // Tenant A: 3 warehouses, 300 products, 150 customers, 75 suppliers
        for (var i = 0; i < 3; i++)
        {
            var wid = Guid.NewGuid();
            TenantAWhIds.Add(wid);
            db.Warehouses.Add(new Warehouse { Id = wid, TenantId = TenantAId, Name = $"G7 Warehouse {i + 1}", Location = "Baghdad", IsActive = true, CreatedAtUtc = baseTime });
        }

        var stockTracker = new Dictionary<(Guid Prod, Guid Wh), decimal>();
        for (var i = 0; i < 300; i++)
        {
            var pid = Guid.NewGuid();
            TenantAProdIds.Add(pid);
            db.Products.Add(new Product
            {
                Id = pid, TenantId = TenantAId, Sku = $"G7P-{i:D4}", Barcode = $"6287000{i:D6}",
                Name = $"G7 Product {i + 1}", Uom = "Carton", IqdPrice = 20000m, UsdPrice = 15m,
                ReorderLevel = 10m, CreatedAtUtc = baseTime
            });
            db.ProductCosts.Add(new ProductCost
            {
                Id = Guid.NewGuid(), TenantId = TenantAId, ProductId = pid,
                CostCurrencyCode = CurrencyCode.IQD, AverageUnitCost = 15000m, UpdatedAtUtc = baseTime
            });
            foreach (var wid in TenantAWhIds)
            {
                stockTracker[(pid, wid)] = 2000m;
                db.StockMovements.Add(new StockMovement
                {
                    Id = Guid.NewGuid(), TenantId = TenantAId, ProductId = pid, WarehouseId = wid,
                    Type = MovementType.PurchaseIn, Quantity = 2000m, UnitCostSnapshot = 15000m,
                    ReferenceNumber = $"G7-OPEN-{i:D4}", CreatedByUserId = ownerA.Id, CreatedAtUtc = baseTime
                });
            }
        }

        var custBal = new Dictionary<(Guid Cust, CurrencyCode Curr), decimal>();
        for (var i = 0; i < 150; i++)
        {
            var cid = Guid.NewGuid();
            TenantACustIds.Add(cid);
            db.Customers.Add(new Customer
            {
                Id = cid, TenantId = TenantAId, Name = $"G7 Customer {i + 1}", City = "Baghdad",
                IqdCreditLimit = 900_000_000m, UsdCreditLimit = 900_000m, IsActive = true, CreatedAtUtc = baseTime
            });
            custBal[(cid, CurrencyCode.IQD)] = 0m;
            custBal[(cid, CurrencyCode.USD)] = 0m;
        }

        var supBal = new Dictionary<(Guid Sup, CurrencyCode Curr), decimal>();
        for (var i = 0; i < 75; i++)
        {
            var sid = Guid.NewGuid();
            TenantASupIds.Add(sid);
            db.Suppliers.Add(new Supplier
            {
                Id = sid, TenantId = TenantAId, Name = $"G7 Supplier {i + 1}", Contact = "0770-000-0000",
                IsActive = true, CreatedAtUtc = baseTime
            });
            supBal[(sid, CurrencyCode.IQD)] = 0m;
            supBal[(sid, CurrencyCode.USD)] = 0m;
        }
        await db.SaveChangesAsync();

        // 500 PurchaseInvoices (3 lines each = 1,500 lines)
        for (var i = 0; i < 500; i++)
        {
            var sid = TenantASupIds[i % 75];
            var wid = TenantAWhIds[i % 3];
            var purId = Guid.NewGuid();
            var ts = baseTime.AddMinutes(i * 30);
            var lines = new List<PurchaseInvoiceLine>(3);
            decimal total = 0m;
            for (var l = 0; l < 3; l++)
            {
                var pid = TenantAProdIds[((i * 3) + l) % 300];
                total += 5m * 15000m;
                lines.Add(new PurchaseInvoiceLine
                {
                    Id = Guid.NewGuid(), TenantId = TenantAId, PurchaseInvoiceId = purId,
                    ProductId = pid, Quantity = 5m, UnitCost = 15000m, UnitCostInCostCurrency = 15000m, LineTotal = 75000m
                });
                stockTracker[(pid, wid)] += 5m;
                db.StockMovements.Add(new StockMovement
                {
                    Id = Guid.NewGuid(), TenantId = TenantAId, ProductId = pid, WarehouseId = wid,
                    Type = MovementType.PurchaseIn, Quantity = 5m, UnitCostSnapshot = 15000m,
                    ReferenceNumber = $"G7-PUR-{i:D4}", RelatedEntityId = purId, CreatedByUserId = ownerA.Id, CreatedAtUtc = ts
                });
            }
            var rem = total - 100000m;
            supBal[(sid, CurrencyCode.IQD)] += rem;
            db.PurchaseInvoices.Add(new PurchaseInvoice
            {
                Id = purId, TenantId = TenantAId, InvoiceNumber = $"G7-PUR-{i:D4}", SupplierId = sid, WarehouseId = wid,
                CurrencyCode = CurrencyCode.IQD, InvoiceExchangeRate = 1m, TotalAmount = total, PaidAmount = 100000m,
                RemainingAmount = rem, Status = PurchaseStatus.Unallocated, IdempotencyKey = $"g7-pur-{i:D4}",
                CreatedByUserId = ownerA.Id, CreatedAtUtc = ts, Lines = lines
            });
            db.SupplierLedgerEntries.Add(new SupplierLedgerEntry
            {
                Id = Guid.NewGuid(), TenantId = TenantAId, SupplierId = sid, CurrencyCode = CurrencyCode.IQD,
                ReferenceNumber = $"G7-PUR-{i:D4}", Description = "G7 Purchase", Credit = total, Debit = 100000m,
                RunningBalance = supBal[(sid, CurrencyCode.IQD)], CreatedByUserId = ownerA.Id, CreatedAtUtc = ts
            });
        }
        await db.SaveChangesAsync();

        // 3,000 SalesInvoices (3 lines each = 9,000 lines) in 3 clean batches of 1,000
        for (var batch = 0; batch < 3; batch++)
        {
            for (var j = 0; j < 1000; j++)
            {
                var i = (batch * 1000) + j;
                var cid = TenantACustIds[i % 150];
                var wid = TenantAWhIds[i % 3];
                var invId = Guid.NewGuid();
                TenantASaleIds.Add(invId);
                var ts = DateTime.UtcNow.AddDays(-(i % 85)).AddSeconds(-i);
                var lines = new List<SalesInvoiceLine>(3);
                for (var l = 0; l < 3; l++)
                {
                    var pid = TenantAProdIds[((i * 3) + l) % 300];
                    lines.Add(new SalesInvoiceLine
                    {
                        Id = Guid.NewGuid(), TenantId = TenantAId, SalesInvoiceId = invId,
                        ProductId = pid, Quantity = 2m, UnitPrice = 20000m, UnitCostAtSale = 15000m, LineTotal = 40000m
                    });
                    stockTracker[(pid, wid)] -= 2m;
                    db.StockMovements.Add(new StockMovement
                    {
                        Id = Guid.NewGuid(), TenantId = TenantAId, ProductId = pid, WarehouseId = wid,
                        Type = MovementType.SaleOut, Quantity = 2m, UnitCostSnapshot = 15000m,
                        ReferenceNumber = $"G7-INV-{i:D4}", RelatedEntityId = invId, CreatedByUserId = ownerA.Id, CreatedAtUtc = ts
                    });
                }
                const decimal total = 120000m;
                const decimal paid = 60000m;
                const decimal rem = 60000m;
                custBal[(cid, CurrencyCode.IQD)] += rem;
                db.SalesInvoices.Add(new SalesInvoice
                {
                    Id = invId, TenantId = TenantAId, InvoiceNumber = $"G7-INV-{i:D4}", CustomerId = cid, WarehouseId = wid,
                    CurrencyCode = CurrencyCode.IQD, InvoiceExchangeRate = 1m, TotalAmount = total, PaidAmount = paid,
                    RemainingAmount = rem, TotalCostAtSale = 90000m, IdempotencyKey = $"g7-sale-{i:D4}",
                    CreatedByUserId = ownerA.Id, CreatedAtUtc = ts, Lines = lines
                });
                db.CustomerLedgerEntries.Add(new CustomerLedgerEntry
                {
                    Id = Guid.NewGuid(), TenantId = TenantAId, CustomerId = cid, CurrencyCode = CurrencyCode.IQD,
                    ReferenceNumber = $"G7-INV-{i:D4}", Description = "G7 Sale", Debit = total, Credit = paid,
                    RunningBalance = custBal[(cid, CurrencyCode.IQD)], CreatedByUserId = ownerA.Id, CreatedAtUtc = ts
                });
            }
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
        }

        // Persist balanced anchor rows
        foreach (var ((pid, wid), qty) in stockTracker)
            db.StockBalances.Add(new StockBalance { Id = Guid.NewGuid(), TenantId = TenantAId, ProductId = pid, WarehouseId = wid, Quantity = qty, UpdatedAtUtc = DateTime.UtcNow });
        foreach (var ((cid, curr), bal) in custBal)
            db.CustomerCurrencyBalances.Add(new CustomerCurrencyBalance { Id = Guid.NewGuid(), TenantId = TenantAId, CustomerId = cid, CurrencyCode = curr, Balance = bal, UpdatedAtUtc = DateTime.UtcNow });
        foreach (var ((sid, curr), bal) in supBal)
            db.SupplierCurrencyBalances.Add(new SupplierCurrencyBalance { Id = Guid.NewGuid(), TenantId = TenantAId, SupplierId = sid, CurrencyCode = curr, Balance = bal, UpdatedAtUtc = DateTime.UtcNow });

        // Tenant B peer data (100 sales invoices for concurrent tenant isolation check)
        var whB = Guid.NewGuid();
        var custB = Guid.NewGuid();
        db.Warehouses.Add(new Warehouse { Id = whB, TenantId = TenantBId, Name = "G7 Peer B WH", Location = "Basra", IsActive = true, CreatedAtUtc = baseTime });
        db.Customers.Add(new Customer { Id = custB, TenantId = TenantBId, Name = "G7 Peer B Cust", City = "Basra", IqdCreditLimit = 10_000_000m, UsdCreditLimit = 10_000m, IsActive = true, CreatedAtUtc = baseTime });
        db.CustomerCurrencyBalances.AddRange(
            new CustomerCurrencyBalance { Id = Guid.NewGuid(), TenantId = TenantBId, CustomerId = custB, CurrencyCode = CurrencyCode.IQD, Balance = 0m, UpdatedAtUtc = baseTime },
            new CustomerCurrencyBalance { Id = Guid.NewGuid(), TenantId = TenantBId, CustomerId = custB, CurrencyCode = CurrencyCode.USD, Balance = 0m, UpdatedAtUtc = baseTime });
        for (var i = 0; i < 100; i++)
        {
            db.SalesInvoices.Add(new SalesInvoice
            {
                Id = Guid.NewGuid(), TenantId = TenantBId, InvoiceNumber = $"G7B-INV-{i:D3}", CustomerId = custB, WarehouseId = whB,
                CurrencyCode = CurrencyCode.IQD, InvoiceExchangeRate = 1m, TotalAmount = 10000m, PaidAmount = 10000m,
                RemainingAmount = 0m, TotalCostAtSale = 8000m, IdempotencyKey = $"g7b-sale-{i:D3}",
                CreatedByUserId = ownerB.Id, CreatedAtUtc = DateTime.UtcNow.AddMinutes(-i)
            });
        }

        await db.SaveChangesAsync();
    }

    public async Task<(HttpClient Client, string Csrf)> CreateClientForAsync(string email)
    {
        var client = CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });
        var resp = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = TestPass });
        resp.EnsureSuccessStatusCode();
        var json = await resp.Content.ReadFromJsonAsync<JsonElement>();
        return (client, json.GetProperty("csrfToken").GetString()!);
    }

    public new async Task DisposeAsync()
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureDeletedAsync();
        await base.DisposeAsync();
    }
}

[Trait("Category", "Gate7")]
public sealed class Gate7ReleaseVerificationTests(Gate7LargeDatasetFactory factory, ITestOutputHelper output)
    : IClassFixture<Gate7LargeDatasetFactory>
{
    private static double Percentile(List<double> sorted, double p)
    {
        if (sorted.Count == 0) return 0;
        var idx = (int)Math.Ceiling((p / 100.0) * sorted.Count) - 1;
        return sorted[Math.Clamp(idx, 0, sorted.Count - 1)];
    }

    [Fact]
    public async Task LargeDataset_Pagination_SustainedLoad30s_TenantIsolation_AndSqlReconciliation()
    {
        var sb = new StringBuilder();
        void Log(string line)
        {
            sb.AppendLine(line);
            output.WriteLine(line);
        }

        Log($"=== TradeCore Gate 7 Release Verification ({DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} UTC) ===");
        Log($"Database: {factory.DatabaseName} on (localdb)\\MSSQLLocalDB");

        // 1. Pre-Flight DB Row Count Verification (Rule 14)
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var tA = factory.TenantAId;
            var products = await db.Products.IgnoreQueryFilters().CountAsync(x => x.TenantId == tA);
            var sales = await db.SalesInvoices.IgnoreQueryFilters().CountAsync(x => x.TenantId == tA);
            var saleLines = await db.SalesInvoiceLines.IgnoreQueryFilters().CountAsync(x => x.TenantId == tA);
            var purchases = await db.PurchaseInvoices.IgnoreQueryFilters().CountAsync(x => x.TenantId == tA);
            var moves = await db.StockMovements.IgnoreQueryFilters().CountAsync(x => x.TenantId == tA);
            var tenantBSales = await db.SalesInvoices.IgnoreQueryFilters().CountAsync(x => x.TenantId == factory.TenantBId);

            Assert.Equal(300, products);
            Assert.Equal(3000, sales);
            Assert.Equal(9000, saleLines);
            Assert.Equal(500, purchases);
            Assert.Equal(11400, moves);
            Assert.Equal(100, tenantBSales);
            Log($"Pre-Flight DB Verified: TenantA(Products={products}, Sales={sales}, SaleLines={saleLines}, Purchases={purchases}, StockMovements={moves}), TenantB(Sales={tenantBSales})");
        }

        var (clientA, csrfA) = await factory.CreateClientForAsync(Gate7LargeDatasetFactory.TenantAEmail);

        // 2. Server-Side Pagination Verification (Sales & Purchases + Clamping + Latency)
        var page1Resp = await clientA.GetAsync("/api/v1/sales-invoices?page=1&pageSize=50");
        Assert.Equal(HttpStatusCode.OK, page1Resp.StatusCode);
        var page1Bytes = await page1Resp.Content.ReadAsByteArrayAsync();
        var page1 = JsonSerializer.Deserialize<PagedResult<SalesInvoiceSummaryDto>>(page1Bytes, TradeCoreWebFactory.JsonOptions)!;
        Assert.Equal(50, page1.Items.Count);
        Assert.Equal(1, page1.Page);
        Assert.Equal(50, page1.PageSize);
        Assert.Equal(3000, page1.TotalCount);
        Assert.Equal(60, page1.TotalPages);
        Assert.True(page1Bytes.Length < 30 * 1024, $"Expected paginated payload < 30KB, got {page1Bytes.Length} bytes");

        var page2Resp = await clientA.GetAsync("/api/v1/sales-invoices?page=2&pageSize=50");
        var page2 = (await page2Resp.Content.ReadFromJsonAsync<PagedResult<SalesInvoiceSummaryDto>>(TradeCoreWebFactory.JsonOptions))!;
        Assert.Equal(50, page2.Items.Count);
        Assert.Empty(page1.Items.Select(x => x.Id).Intersect(page2.Items.Select(x => x.Id)));
        Assert.True(page1.Items.Last().CreatedAtUtc >= page2.Items.First().CreatedAtUtc);

        var clampedResp = await clientA.GetAsync("/api/v1/sales-invoices?page=0&pageSize=9999");
        var clamped = (await clampedResp.Content.ReadFromJsonAsync<PagedResult<SalesInvoiceSummaryDto>>(TradeCoreWebFactory.JsonOptions))!;
        Assert.Equal(1, clamped.Page);
        Assert.Equal(100, clamped.PageSize);
        Assert.Equal(100, clamped.Items.Count);

        var purPage1Resp = await clientA.GetAsync("/api/v1/purchase-invoices?page=1&pageSize=50");
        var purPage1 = (await purPage1Resp.Content.ReadFromJsonAsync<PagedResult<PurchaseInvoiceSummaryDto>>(TradeCoreWebFactory.JsonOptions))!;
        Assert.Equal(50, purPage1.Items.Count);
        Assert.Equal(500, purPage1.TotalCount);
        Assert.Equal(10, purPage1.TotalPages);

        // Measure paginated sales p50/p95 across 20 calls on 3,000-invoice dataset
        var pageLatencies = new List<double>(20);
        for (var i = 0; i < 20; i++)
        {
            var sw = Stopwatch.StartNew();
            var r = await clientA.GetAsync($"/api/v1/sales-invoices?page={(i % 5) + 1}&pageSize=50");
            sw.Stop();
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
            pageLatencies.Add(sw.Elapsed.TotalMilliseconds);
        }
        pageLatencies.Sort();
        Log($"Pagination Verified (3,000 sales / 500 purchases): Sales Page1 Payload={page1Bytes.Length / 1024.0:F1}KB, p50={Percentile(pageLatencies, 50):F2}ms, p95={Percentile(pageLatencies, 95):F2}ms, Clamping(page=0->1, pageSize=9999->100)=PASS");

        // 3. Sustained 30-Second Mixed Load + Concurrent Tenant Isolation (8 Workers: 6 Tenant A + 2 Tenant B)
        var workersA = new List<(HttpClient Client, string Csrf)>(6);
        for (var i = 0; i < 6; i++)
            workersA.Add(await factory.CreateClientForAsync(Gate7LargeDatasetFactory.TenantAEmail));
        var workersB = new List<(HttpClient Client, string Csrf)>(2);
        for (var i = 0; i < 2; i++)
            workersB.Add(await factory.CreateClientForAsync(Gate7LargeDatasetFactory.TenantBEmail));

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var heapStartMb = GC.GetTotalMemory(true) / (1024.0 * 1024.0);
        var wsStartMb = Process.GetCurrentProcess().WorkingSet64 / (1024.0 * 1024.0);

        long totalSent = 0, ok2xx = 0, conflict409 = 0, expectedIdor404 = 0, err5xx = 0, unexpectedOther = 0, tenantLeaks = 0;
        long readSalesCount = 0, readDashCount = 0, writeSaleCount = 0, writeRcptCount = 0, writeTrfCount = 0, tenantBProbeCount = 0;
        var allLatencies = new ConcurrentBag<double>();

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var loadSw = Stopwatch.StartNew();

        double heapMidMb = 0;
        var midSampler = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(15));
            heapMidMb = GC.GetTotalMemory(false) / (1024.0 * 1024.0);
        });

        var workerTasks = new List<Task>(8);
        for (var w = 0; w < 6; w++)
        {
            var workerIdx = w;
            var (wc, wcsrf) = workersA[w];
            workerTasks.Add(Task.Run(async () =>
            {
                var iter = 0;
                while (!cts.IsCancellationRequested)
                {
                    iter++;
                    var op = iter % 10;
                    var sw = Stopwatch.StartNew();
                    HttpResponseMessage resp;
                    try
                    {
                        if (op is 0 or 1 or 2)
                        {
                            Interlocked.Increment(ref readSalesCount);
                            resp = await wc.GetAsync($"/api/v1/sales-invoices?page={(iter % 5) + 1}&pageSize=50");
                        }
                        else if (op is 3 or 4)
                        {
                            Interlocked.Increment(ref readDashCount);
                            resp = await wc.GetAsync(op == 3 ? "/api/v1/dashboard" : "/api/v1/reports/operational");
                        }
                        else if (op is 5 or 6)
                        {
                            Interlocked.Increment(ref writeSaleCount);
                            var pid = factory.TenantAProdIds[(workerIdx * 7 + iter) % 300];
                            var cid = factory.TenantACustIds[(workerIdx * 11 + iter) % 150];
                            resp = await TradeCoreWebFactory.PostAuthorizedAsync(wc, wcsrf, "/api/v1/sales-invoices",
                                new
                                {
                                    customerId = cid,
                                    warehouseId = factory.TenantAWhIds[0],
                                    currencyCode = CurrencyCode.IQD,
                                    paidAmount = 5000m,
                                    creditOverrideRequested = false,
                                    lines = new[] { new SalesLineRequest(pid, 1m) }
                                },
                                $"g7-load-s-{workerIdx}-{iter}-{Guid.NewGuid():N}");
                        }
                        else if (op == 7)
                        {
                            Interlocked.Increment(ref writeRcptCount);
                            var cid = factory.TenantACustIds[(workerIdx * 13 + iter) % 150];
                            resp = await TradeCoreWebFactory.PostAuthorizedAsync(wc, wcsrf, $"/api/v1/customers/{cid}/receipts",
                                new { currencyCode = CurrencyCode.IQD, amount = 5000m, referenceNumber = $"G7R-{workerIdx}-{iter}", description = "Load receipt" },
                                $"g7-load-r-{workerIdx}-{iter}-{Guid.NewGuid():N}");
                        }
                        else
                        {
                            Interlocked.Increment(ref writeTrfCount);
                            var pid = factory.TenantAProdIds[(workerIdx * 5 + iter) % 300];
                            var fromW = iter % 2 == 0 ? factory.TenantAWhIds[0] : factory.TenantAWhIds[1];
                            var toW = iter % 2 == 0 ? factory.TenantAWhIds[1] : factory.TenantAWhIds[0];
                            resp = await TradeCoreWebFactory.PostAuthorizedAsync(wc, wcsrf, "/api/v1/inventory/transfers",
                                new { productId = pid, fromWarehouseId = fromW, toWarehouseId = toW, quantity = 1m },
                                $"g7-load-t-{workerIdx}-{iter}-{Guid.NewGuid():N}");
                        }

                        sw.Stop();
                        allLatencies.Add(sw.Elapsed.TotalMilliseconds);
                        Interlocked.Increment(ref totalSent);

                        var code = (int)resp.StatusCode;
                        if (code is >= 200 and < 300) Interlocked.Increment(ref ok2xx);
                        else if (code == 409) Interlocked.Increment(ref conflict409);
                        else if (code >= 500) Interlocked.Increment(ref err5xx);
                        else Interlocked.Increment(ref unexpectedOther);
                    }
                    catch (OperationCanceledException) { break; }
                }
            }));
        }

        // 2 Tenant B workers continuously probing isolation under load
        for (var b = 0; b < 2; b++)
        {
            var (wb, _) = workersB[b];
            workerTasks.Add(Task.Run(async () =>
            {
                var iter = 0;
                while (!cts.IsCancellationRequested)
                {
                    iter++;
                    var sw = Stopwatch.StartNew();
                    try
                    {
                        Interlocked.Increment(ref tenantBProbeCount);
                        if (iter % 2 == 0)
                        {
                            var r = await wb.GetAsync("/api/v1/sales-invoices?page=1&pageSize=50");
                            sw.Stop();
                            allLatencies.Add(sw.Elapsed.TotalMilliseconds);
                            Interlocked.Increment(ref totalSent);
                            if (r.StatusCode == HttpStatusCode.OK)
                            {
                                Interlocked.Increment(ref ok2xx);
                                var paged = await r.Content.ReadFromJsonAsync<PagedResult<SalesInvoiceSummaryDto>>(TradeCoreWebFactory.JsonOptions);
                                if (paged is null || paged.TotalCount != 100 || paged.Items.Any(x => factory.TenantASaleIds.Contains(x.Id)))
                                    Interlocked.Increment(ref tenantLeaks);
                            }
                            else if ((int)r.StatusCode >= 500) Interlocked.Increment(ref err5xx);
                            else Interlocked.Increment(ref unexpectedOther);
                        }
                        else
                        {
                            // Cross-tenant IDOR attempt against Tenant A's customer statement -> MUST be 404
                            var targetCustA = factory.TenantACustIds[iter % 150];
                            var r = await wb.GetAsync($"/api/v1/customers/{targetCustA}/statement?currency=IQD");
                            sw.Stop();
                            allLatencies.Add(sw.Elapsed.TotalMilliseconds);
                            Interlocked.Increment(ref totalSent);
                            if (r.StatusCode == HttpStatusCode.NotFound) Interlocked.Increment(ref expectedIdor404);
                            else
                            {
                                Interlocked.Increment(ref tenantLeaks);
                                if ((int)r.StatusCode >= 500) Interlocked.Increment(ref err5xx);
                                else Interlocked.Increment(ref unexpectedOther);
                            }
                        }
                    }
                    catch (OperationCanceledException) { break; }
                }
            }));
        }

        await Task.WhenAll(workerTasks);
        await midSampler;
        loadSw.Stop();

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var heapEndMb = GC.GetTotalMemory(true) / (1024.0 * 1024.0);
        var wsEndMb = Process.GetCurrentProcess().WorkingSet64 / (1024.0 * 1024.0);

        var sortedLat = allLatencies.ToList();
        sortedLat.Sort();

        // Reconcile totals (Rule 14)
        Assert.Equal(totalSent, ok2xx + conflict409 + expectedIdor404 + err5xx + unexpectedOther);
        Assert.Equal(totalSent, readSalesCount + readDashCount + writeSaleCount + writeRcptCount + writeTrfCount + tenantBProbeCount);
        Assert.Equal(0, err5xx);
        Assert.Equal(0, unexpectedOther);
        Assert.Equal(0, tenantLeaks);

        Log($"Sustained 30s Mixed Load (8 workers): Elapsed={loadSw.Elapsed.TotalSeconds:F2}s, TotalReqs={totalSent}, Throughput={totalSent / loadSw.Elapsed.TotalSeconds:F1} req/s, p50={Percentile(sortedLat, 50):F2}ms, p95={Percentile(sortedLat, 95):F2}ms, p99={Percentile(sortedLat, 99):F2}ms");
        Log($"Reconciled Statuses: Ok2xx={ok2xx}, ExpectedConflict409={conflict409}, ExpectedIdor404={expectedIdor404}, Server5xx={err5xx}, Unexpected={unexpectedOther}, TenantLeaks={tenantLeaks}");
        Log($"Reconciled Breakdown: PaginatedSalesReads={readSalesCount}, DashReportReads={readDashCount}, SalesWrites={writeSaleCount}, ReceiptWrites={writeRcptCount}, TransferWrites={writeTrfCount}, TenantBIsolationProbes={tenantBProbeCount}");
        Log($"Memory Stability (30s bounded sustained load — PARTIAL vs multi-hour soak): ManagedHeap Start={heapStartMb:F2}MB Mid(15s)={heapMidMb:F2}MB End(post-GC)={heapEndMb:F2}MB (Delta={heapEndMb - heapStartMb:+0.00;-0.00}MB), WorkingSet Start={wsStartMb:F2}MB End={wsEndMb:F2}MB");

        // 4. Direct SQL Server Ledger Reconciliation AFTER Sustained Load (Rule 14)
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var tA = factory.TenantAId;

            var stockBalances = await db.StockBalances.IgnoreQueryFilters().Where(b => b.TenantId == tA).ToListAsync();
            var stockMoves = await db.StockMovements.IgnoreQueryFilters().Where(m => m.TenantId == tA).ToListAsync();
            var movesByKey = stockMoves.ToLookup(m => (m.ProductId, m.WarehouseId));

            foreach (var bal in stockBalances)
            {
                var moves = movesByKey[(bal.ProductId, bal.WarehouseId)];
                var sumIn = moves.Where(m => m.Type is MovementType.PurchaseIn or MovementType.TransferIn or MovementType.SalesReturnIn or MovementType.AdjustmentIn).Sum(m => m.Quantity);
                var sumOut = moves.Where(m => m.Type is MovementType.SaleOut or MovementType.TransferOut or MovementType.PurchaseVoidOut or MovementType.PurchaseReturnOut or MovementType.AdjustmentOut).Sum(m => m.Quantity);
                Assert.Equal(sumIn - sumOut, bal.Quantity);
                Assert.True(bal.Quantity >= 0m);
            }

            var custBalances = await db.CustomerCurrencyBalances.IgnoreQueryFilters().Where(b => b.TenantId == tA).ToListAsync();
            var custEntries = await db.CustomerLedgerEntries.IgnoreQueryFilters().Where(e => e.TenantId == tA).ToListAsync();
            var custByKey = custEntries.ToLookup(e => (e.CustomerId, e.CurrencyCode));
            foreach (var cb in custBalances)
            {
                var sum = custByKey[(cb.CustomerId, cb.CurrencyCode)].Sum(e => e.Debit - e.Credit);
                Assert.Equal(sum, cb.Balance);
            }

            var supBalances = await db.SupplierCurrencyBalances.IgnoreQueryFilters().Where(b => b.TenantId == tA).ToListAsync();
            var supEntries = await db.SupplierLedgerEntries.IgnoreQueryFilters().Where(e => e.TenantId == tA).ToListAsync();
            var supByKey = supEntries.ToLookup(e => (e.SupplierId, e.CurrencyCode));
            foreach (var sbRow in supBalances)
            {
                var sum = supByKey[(sbRow.SupplierId, sbRow.CurrencyCode)].Sum(e => e.Credit - e.Debit);
                Assert.Equal(sum, sbRow.Balance);
            }

            Log($"Direct SQL Ledger Reconciliation AFTER 30s Sustained Load: PASS (StockBalances={stockBalances.Count}, CustomerBalances={custBalances.Count}, SupplierBalances={supBalances.Count} — 0 discrepancies)");
        }

        var outPath = Environment.GetEnvironmentVariable("TRADECORE_GATE7_OUT");
        if (!string.IsNullOrWhiteSpace(outPath))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath))!);
            await File.WriteAllTextAsync(outPath, sb.ToString(), Encoding.UTF8);
        }
    }
}
