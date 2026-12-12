using System.Data.Common;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using CodeVerseTrade.Application.Features.Sales.CreateSalesInvoice;
using CodeVerseTrade.Domain.Entities;
using CodeVerseTrade.Domain.Enums;
using CodeVerseTrade.Infrastructure.Data;
using CodeVerseTrade.Infrastructure.Identity;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;

namespace CodeVerseTrade.IntegrationTests;

public sealed class SqlQueryCounterInterceptor : DbCommandInterceptor
{
    private long _count;
    public long Count => Interlocked.Read(ref _count);
    public void Reset() => Interlocked.Exchange(ref _count, 0);

    public override InterceptionResult<DbDataReader> ReaderExecuting(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        Interlocked.Increment(ref _count);
        return result;
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken ct = default)
    {
        Interlocked.Increment(ref _count);
        return ValueTask.FromResult(result);
    }

    public override InterceptionResult<object> ScalarExecuting(
        DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
    {
        Interlocked.Increment(ref _count);
        return result;
    }

    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken ct = default)
    {
        Interlocked.Increment(ref _count);
        return ValueTask.FromResult(result);
    }
}

public sealed class PopulatedPerfFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public string DatabaseName { get; } = $"CodeVerseTrade_Perf_{Guid.NewGuid():N}";
    public string ConnectionString =>
        $"Server=(localdb)\\MSSQLLocalDB;Database={DatabaseName};Trusted_Connection=True;TrustServerCertificate=True;MultipleActiveResultSets=True";

    public SqlQueryCounterInterceptor SqlCounter { get; } = new();

    public Guid PerfTenantId { get; } = Guid.NewGuid();
    public Guid NoiseTenantId { get; } = Guid.NewGuid();
    public List<Guid> WarehouseIds { get; } = [];
    public List<Guid> ProductIds { get; } = [];
    public List<Guid> CustomerIds { get; } = [];
    public List<Guid> SupplierIds { get; } = [];

    // TEST-ONLY credentials
    public const string PerfOwnerEmail = "perf-owner@tradecore.test";
    public const string PerfPassword = "TradeCore!Test123";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:DefaultConnection", ConnectionString);
        builder.UseSetting("AutoSeedDemoData", "false");
        builder.ConfigureServices(services =>
        {
            var descriptor = services.SingleOrDefault(d => d.ServiceType == typeof(DbContextOptions<AppDbContext>));
            if (descriptor is not null) services.Remove(descriptor);

            services.AddDbContext<AppDbContext>(options =>
                options.UseSqlServer(ConnectionString, sql =>
                {
                    sql.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName);
                    sql.CommandTimeout(60);
                })
                .AddInterceptors(SqlCounter));
        });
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
            new Tenant { Id = PerfTenantId, Name = "Perf Wholesale Co", IsActive = true, CreatedAtUtc = baseTime },
            new Tenant { Id = NoiseTenantId, Name = "Noise Tenant Co", IsActive = true, CreatedAtUtc = baseTime });
        await db.SaveChangesAsync();

        var owner = new ApplicationUser
        {
            Id = Guid.NewGuid(), TenantId = PerfTenantId, UserName = PerfOwnerEmail,
            Email = PerfOwnerEmail, EmailConfirmed = true, FullName = "Perf Owner",
            IsActive = true, CreatedAtUtc = baseTime
        };
        var createRes = await userManager.CreateAsync(owner, PerfPassword);
        if (!createRes.Succeeded) throw new InvalidOperationException("Failed to create perf owner.");
        await userManager.AddToRoleAsync(owner, TradeRoles.Owner);

        // Seed 3 warehouses
        for (var i = 0; i < 3; i++)
        {
            var whId = Guid.NewGuid();
            WarehouseIds.Add(whId);
            db.Warehouses.Add(new Warehouse
            {
                Id = whId, TenantId = PerfTenantId, Name = $"Perf Warehouse {i + 1}",
                Location = "Baghdad", IsActive = true, CreatedAtUtc = baseTime
            });
        }

        // Seed 200 products + 200 ProductCosts + 600 StockBalances (500 units each -> 1500 per product)
        var stockTracker = new Dictionary<(Guid Prod, Guid Wh), decimal>();
        for (var i = 0; i < 200; i++)
        {
            var pid = Guid.NewGuid();
            ProductIds.Add(pid);
            var isUsd = i % 5 == 0;
            db.Products.Add(new Product
            {
                Id = pid, TenantId = PerfTenantId, Sku = $"PERF-{i:D4}", Barcode = $"6289000{i:D6}",
                Name = $"Wholesale Product {i + 1}", Uom = "Carton",
                IqdPrice = 20000m + (i * 100m), UsdPrice = 15m + (i * 0.25m),
                ReorderLevel = i < 15 ? 600m : 10m, CreatedAtUtc = baseTime
            });
            db.ProductCosts.Add(new ProductCost
            {
                Id = Guid.NewGuid(), TenantId = PerfTenantId, ProductId = pid,
                CostCurrencyCode = isUsd ? CurrencyCode.USD : CurrencyCode.IQD,
                AverageUnitCost = isUsd ? 12m : 15000m, UpdatedAtUtc = baseTime
            });

            foreach (var whId in WarehouseIds)
            {
                stockTracker[(pid, whId)] = 500m;
                db.StockMovements.Add(new StockMovement
                {
                    Id = Guid.NewGuid(), TenantId = PerfTenantId, ProductId = pid, WarehouseId = whId,
                    Type = MovementType.PurchaseIn, Quantity = 500m,
                    UnitCostSnapshot = isUsd ? 12m : 15000m, ReferenceNumber = $"OPEN-{i:D4}",
                    CreatedByUserId = owner.Id, CreatedAtUtc = baseTime
                });
            }
        }

        // Seed 100 customers + 200 currency balances
        var custBalTracker = new Dictionary<(Guid Cust, CurrencyCode Curr), decimal>();
        for (var i = 0; i < 100; i++)
        {
            var cid = Guid.NewGuid();
            CustomerIds.Add(cid);
            db.Customers.Add(new Customer
            {
                Id = cid, TenantId = PerfTenantId, Name = $"Customer {i + 1}", City = "Baghdad",
                IqdCreditLimit = 500_000_000m, UsdCreditLimit = 500_000m, IsActive = true, CreatedAtUtc = baseTime
            });
            custBalTracker[(cid, CurrencyCode.IQD)] = 0m;
            custBalTracker[(cid, CurrencyCode.USD)] = 0m;
        }

        // Seed 50 suppliers + 100 currency balances
        var supBalTracker = new Dictionary<(Guid Sup, CurrencyCode Curr), decimal>();
        for (var i = 0; i < 50; i++)
        {
            var sid = Guid.NewGuid();
            SupplierIds.Add(sid);
            db.Suppliers.Add(new Supplier
            {
                Id = sid, TenantId = PerfTenantId, Name = $"Supplier {i + 1}", Contact = "0770-000-0000",
                IsActive = true, CreatedAtUtc = baseTime
            });
            supBalTracker[(sid, CurrencyCode.IQD)] = 0m;
            supBalTracker[(sid, CurrencyCode.USD)] = 0m;
        }

        await db.SaveChangesAsync();

        // Seed 200 PurchaseInvoices (3 lines each = 600 lines + 600 movements + 200 ledger entries)
        for (var i = 0; i < 200; i++)
        {
            var supId = SupplierIds[i % 50];
            var whId = WarehouseIds[i % 3];
            var purId = Guid.NewGuid();
            var ts = baseTime.AddHours(i * 4);
            var lines = new List<PurchaseInvoiceLine>(3);
            decimal total = 0m;

            for (var l = 0; l < 3; l++)
            {
                var prodIdx = ((i * 3) + l) % 200;
                if (prodIdx % 5 == 0) prodIdx = (prodIdx + 1) % 200; // IQD cost products
                var pid = ProductIds[prodIdx];
                var qty = 5m;
                var unitCost = 15000m;
                total += qty * unitCost;
                lines.Add(new PurchaseInvoiceLine
                {
                    Id = Guid.NewGuid(), TenantId = PerfTenantId, PurchaseInvoiceId = purId,
                    ProductId = pid, Quantity = qty, UnitCost = unitCost, UnitCostInCostCurrency = unitCost,
                    LineTotal = qty * unitCost
                });
                stockTracker[(pid, whId)] += qty;
                db.StockMovements.Add(new StockMovement
                {
                    Id = Guid.NewGuid(), TenantId = PerfTenantId, ProductId = pid, WarehouseId = whId,
                    Type = MovementType.PurchaseIn, Quantity = qty, UnitCostSnapshot = unitCost,
                    ReferenceNumber = $"PUR-PERF-{i:D4}", RelatedEntityId = purId,
                    CreatedByUserId = owner.Id, CreatedAtUtc = ts
                });
            }

            var paid = 100000m;
            var rem = total - paid;
            supBalTracker[(supId, CurrencyCode.IQD)] += rem;

            db.PurchaseInvoices.Add(new PurchaseInvoice
            {
                Id = purId, TenantId = PerfTenantId, InvoiceNumber = $"PUR-PERF-{i:D4}",
                SupplierId = supId, WarehouseId = whId, CurrencyCode = CurrencyCode.IQD,
                InvoiceExchangeRate = 1m, TotalAmount = total, PaidAmount = paid, RemainingAmount = rem,
                Status = PurchaseStatus.Unallocated, IdempotencyKey = $"seed-pur-{i:D4}",
                CreatedByUserId = owner.Id, CreatedAtUtc = ts, Lines = lines
            });

            db.SupplierLedgerEntries.Add(new SupplierLedgerEntry
            {
                Id = Guid.NewGuid(), TenantId = PerfTenantId, SupplierId = supId, CurrencyCode = CurrencyCode.IQD,
                ReferenceNumber = $"PUR-PERF-{i:D4}", Description = "Seed Purchase",
                Credit = total, Debit = paid, RunningBalance = supBalTracker[(supId, CurrencyCode.IQD)],
                CreatedByUserId = owner.Id, CreatedAtUtc = ts
            });
        }

        // Seed 1,000 SalesInvoices (3 lines each = 3,000 lines + 3,000 movements + 1,000 ledger entries across 0-90 days)
        for (var i = 0; i < 1000; i++)
        {
            var custId = CustomerIds[i % 100];
            var whId = WarehouseIds[i % 3];
            var invId = Guid.NewGuid();
            var ts = DateTime.UtcNow.AddDays(-(i % 85)).AddMinutes(-i);
            var lines = new List<SalesInvoiceLine>(3);
            decimal total = 0m;
            decimal costTotal = 0m;

            for (var l = 0; l < 3; l++)
            {
                var prodIdx = ((i * 3) + l) % 200;
                if (prodIdx % 5 == 0) prodIdx = (prodIdx + 1) % 200; // IQD
                var pid = ProductIds[prodIdx];
                var qty = 2m;
                var price = 20000m;
                var cost = 15000m;
                total += qty * price;
                costTotal += qty * cost;
                lines.Add(new SalesInvoiceLine
                {
                    Id = Guid.NewGuid(), TenantId = PerfTenantId, SalesInvoiceId = invId,
                    ProductId = pid, Quantity = qty, UnitPrice = price, UnitCostAtSale = cost,
                    LineTotal = qty * price
                });
                stockTracker[(pid, whId)] -= qty;
                db.StockMovements.Add(new StockMovement
                {
                    Id = Guid.NewGuid(), TenantId = PerfTenantId, ProductId = pid, WarehouseId = whId,
                    Type = MovementType.SaleOut, Quantity = qty, UnitCostSnapshot = cost,
                    ReferenceNumber = $"INV-PERF-{i:D4}", RelatedEntityId = invId,
                    CreatedByUserId = owner.Id, CreatedAtUtc = ts
                });
            }

            var paid = 60000m;
            var rem = total - paid;
            custBalTracker[(custId, CurrencyCode.IQD)] += rem;

            db.SalesInvoices.Add(new SalesInvoice
            {
                Id = invId, TenantId = PerfTenantId, InvoiceNumber = $"INV-PERF-{i:D4}",
                CustomerId = custId, WarehouseId = whId, CurrencyCode = CurrencyCode.IQD,
                InvoiceExchangeRate = 1m, TotalAmount = total, PaidAmount = paid, RemainingAmount = rem,
                TotalCostAtSale = costTotal, IdempotencyKey = $"seed-sale-{i:D4}",
                CreatedByUserId = owner.Id, CreatedAtUtc = ts, Lines = lines
            });

            db.CustomerLedgerEntries.Add(new CustomerLedgerEntry
            {
                Id = Guid.NewGuid(), TenantId = PerfTenantId, CustomerId = custId, CurrencyCode = CurrencyCode.IQD,
                ReferenceNumber = $"INV-PERF-{i:D4}", Description = "Seed Sale",
                Debit = total, Credit = paid, RunningBalance = custBalTracker[(custId, CurrencyCode.IQD)],
                CreatedByUserId = owner.Id, CreatedAtUtc = ts
            });
        }

        // Persist final balanced StockBalances, CustomerCurrencyBalances, SupplierCurrencyBalances
        foreach (var ((pid, whId), qty) in stockTracker)
        {
            db.StockBalances.Add(new StockBalance
            {
                Id = Guid.NewGuid(), TenantId = PerfTenantId, ProductId = pid, WarehouseId = whId,
                Quantity = qty, UpdatedAtUtc = DateTime.UtcNow
            });
        }
        foreach (var ((cid, curr), bal) in custBalTracker)
        {
            db.CustomerCurrencyBalances.Add(new CustomerCurrencyBalance
            {
                Id = Guid.NewGuid(), TenantId = PerfTenantId, CustomerId = cid, CurrencyCode = curr,
                Balance = bal, UpdatedAtUtc = DateTime.UtcNow
            });
        }
        foreach (var ((sid, curr), bal) in supBalTracker)
        {
            db.SupplierCurrencyBalances.Add(new SupplierCurrencyBalance
            {
                Id = Guid.NewGuid(), TenantId = PerfTenantId, SupplierId = sid, CurrencyCode = curr,
                Balance = bal, UpdatedAtUtc = DateTime.UtcNow
            });
        }

        // Noise tenant data (multi-tenant selectivity verification)
        var noiseWh = Guid.NewGuid();
        var noiseCust = Guid.NewGuid();
        db.Warehouses.Add(new Warehouse { Id = noiseWh, TenantId = NoiseTenantId, Name = "Noise WH", Location = "Basra", IsActive = true, CreatedAtUtc = baseTime });
        db.Customers.Add(new Customer { Id = noiseCust, TenantId = NoiseTenantId, Name = "Noise Cust", City = "Basra", IqdCreditLimit = 1_000_000m, UsdCreditLimit = 1000m, IsActive = true, CreatedAtUtc = baseTime });
        for (var i = 0; i < 50; i++)
        {
            db.Products.Add(new Product
            {
                Id = Guid.NewGuid(), TenantId = NoiseTenantId, Sku = $"NOISE-{i:D3}",
                Name = $"Noise Prod {i}", Uom = "Box", IqdPrice = 10000m, UsdPrice = 7m, ReorderLevel = 5m, CreatedAtUtc = baseTime
            });
        }

        await db.SaveChangesAsync();
    }

    public async Task<(HttpClient Client, string Csrf)> CreatePerfClientAsync()
    {
        var client = CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });
        var loginResp = await client.PostAsJsonAsync("/api/v1/auth/login", new { email = PerfOwnerEmail, password = PerfPassword });
        loginResp.EnsureSuccessStatusCode();
        var json = await loginResp.Content.ReadFromJsonAsync<JsonElement>();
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

[Trait("Category", "Performance")]
public sealed class PerformanceBenchmarkTests(PopulatedPerfFactory factory, ITestOutputHelper output)
    : IClassFixture<PopulatedPerfFactory>
{
    private static double Percentile(List<double> sorted, double p)
    {
        if (sorted.Count == 0) return 0;
        var idx = (int)Math.Ceiling((p / 100.0) * sorted.Count) - 1;
        return sorted[Math.Clamp(idx, 0, sorted.Count - 1)];
    }

    [Fact]
    public async Task PopulatedDataset_ApiLatency_SqlQueries_ConcurrentLoad_Memory_AndSqlReconciliation()
    {
        var sb = new StringBuilder();
        void Log(string line)
        {
            sb.AppendLine(line);
            output.WriteLine(line);
        }

        Log($"=== TradeCore Phase 6 Performance Benchmark ({DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} UTC) ===");
        Log($"Database: {factory.DatabaseName} on (localdb)\\MSSQLLocalDB");

        // 1. Pre-Flight DB Row Count Verification (Rule 14)
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var tId = factory.PerfTenantId;
            var prodCount = await db.Products.IgnoreQueryFilters().CountAsync(x => x.TenantId == tId);
            var custCount = await db.Customers.IgnoreQueryFilters().CountAsync(x => x.TenantId == tId);
            var supCount = await db.Suppliers.IgnoreQueryFilters().CountAsync(x => x.TenantId == tId);
            var saleCount = await db.SalesInvoices.IgnoreQueryFilters().CountAsync(x => x.TenantId == tId);
            var saleLineCount = await db.SalesInvoiceLines.IgnoreQueryFilters().CountAsync(x => x.TenantId == tId);
            var purCount = await db.PurchaseInvoices.IgnoreQueryFilters().CountAsync(x => x.TenantId == tId);
            var moveCount = await db.StockMovements.IgnoreQueryFilters().CountAsync(x => x.TenantId == tId);

            Assert.Equal(200, prodCount);
            Assert.Equal(100, custCount);
            Assert.Equal(50, supCount);
            Assert.Equal(1000, saleCount);
            Assert.Equal(3000, saleLineCount);
            Assert.Equal(200, purCount);
            Assert.Equal(4200, moveCount);

            Log($"Pre-Flight DB Verified: Products={prodCount}, Customers={custCount}, Suppliers={supCount}, SalesInvoices={saleCount} ({saleLineCount} lines), PurchaseInvoices={purCount}, StockMovements={moveCount}");
        }

        var (client, csrf) = await factory.CreatePerfClientAsync();

        // Warmup all routes
        string[] readEndpoints =
        [
            "/api/v1/dashboard",
            "/api/v1/reports/operational",
            "/api/v1/sales-invoices",
            "/api/v1/purchase-invoices",
            "/api/v1/products"
        ];
        foreach (var ep in readEndpoints)
        {
            var warm = await client.GetAsync(ep);
            Assert.Equal(HttpStatusCode.OK, warm.StatusCode);
        }

        // Memory baseline (before measured run)
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var heapBeforeMb = GC.GetTotalMemory(true) / (1024.0 * 1024.0);
        var wsBeforeMb = Process.GetCurrentProcess().WorkingSet64 / (1024.0 * 1024.0);

        Log("");
        Log("| Endpoint | Samples | p50 (ms) | p95 (ms) | p99 (ms) | Mean (ms) | SQL Queries/Req | Payload (KB) |");
        Log("|---|---:|---:|---:|---:|---:|---:|---:|");

        const int iterations = 25;
        foreach (var ep in readEndpoints)
        {
            var latencies = new List<double>(iterations);
            long totalSql = 0;
            long lastBytes = 0;

            for (var i = 0; i < iterations; i++)
            {
                factory.SqlCounter.Reset();
                var sw = Stopwatch.StartNew();
                var resp = await client.GetAsync(ep);
                var body = await resp.Content.ReadAsByteArrayAsync();
                sw.Stop();
                Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

                latencies.Add(sw.Elapsed.TotalMilliseconds);
                totalSql += factory.SqlCounter.Count;
                lastBytes = body.Length;
            }

            latencies.Sort();
            var sqlPerReq = (double)totalSql / iterations;
            Log($"| `GET {ep}` | {iterations} | {Percentile(latencies, 50):F2} | {Percentile(latencies, 95):F2} | {Percentile(latencies, 99):F2} | {latencies.Average():F2} | {sqlPerReq:F1} | {lastBytes / 1024.0:F1} |");
        }

        // Measure sequential POST /api/v1/sales-invoices (10 writes)
        var writeLatencies = new List<double>(10);
        long writeSqlTotal = 0;
        var iqdProductId = factory.ProductIds[1]; // IQD cost product
        var wh0 = factory.WarehouseIds[0];
        var wh1 = factory.WarehouseIds[1];

        for (var i = 0; i < 10; i++)
        {
            factory.SqlCounter.Reset();
            var sw = Stopwatch.StartNew();
            var resp = await TradeCoreWebFactory.PostAuthorizedAsync(client, csrf, "/api/v1/sales-invoices",
                new
                {
                    customerId = factory.CustomerIds[i % 20],
                    warehouseId = wh0,
                    currencyCode = CurrencyCode.IQD,
                    paidAmount = 10000m,
                    creditOverrideRequested = false,
                    lines = new[] { new SalesLineRequest(iqdProductId, 1m) }
                },
                $"perf-seq-sale-{i}-{Guid.NewGuid():N}");
            sw.Stop();
            Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
            writeLatencies.Add(sw.Elapsed.TotalMilliseconds);
            writeSqlTotal += factory.SqlCounter.Count;
        }
        writeLatencies.Sort();
        Log($"| `POST /api/v1/sales-invoices` | 10 | {Percentile(writeLatencies, 50):F2} | {Percentile(writeLatencies, 95):F2} | {Percentile(writeLatencies, 99):F2} | {writeLatencies.Average():F2} | {writeSqlTotal / 10.0:F1} | - |");

        // 2. Concurrent Financial Transactions Load (32 parallel requests across 8 authenticated workers)
        var workers = new List<(HttpClient Client, string Csrf)>(8);
        for (var w = 0; w < 8; w++)
            workers.Add(await factory.CreatePerfClientAsync());

        var concLatencies = new List<double>(32);
        var concSw = Stopwatch.StartNew();
        var tasks = new List<Task<(HttpStatusCode Status, double Ms)>>(32);

        for (var i = 0; i < 32; i++)
        {
            var idx = i;
            var (wc, wcsrf) = workers[idx % 8];
            tasks.Add(Task.Run(async () =>
            {
                var sw = Stopwatch.StartNew();
                HttpResponseMessage r;
                if (idx < 16)
                {
                    // 16 concurrent sales on distinct products/customers (some shared to exercise UPDLOCK)
                    var pid = factory.ProductIds[(idx % 4) * 5 + 1];
                    r = await TradeCoreWebFactory.PostAuthorizedAsync(wc, wcsrf, "/api/v1/sales-invoices",
                        new
                        {
                            customerId = factory.CustomerIds[idx % 8],
                            warehouseId = wh0,
                            currencyCode = CurrencyCode.IQD,
                            paidAmount = 5000m,
                            creditOverrideRequested = false,
                            lines = new[] { new SalesLineRequest(pid, 1m) }
                        },
                        $"perf-conc-sale-{idx}-{Guid.NewGuid():N}");
                }
                else if (idx < 24)
                {
                    // 8 concurrent customer receipts
                    r = await TradeCoreWebFactory.PostAuthorizedAsync(wc, wcsrf, $"/api/v1/customers/{factory.CustomerIds[idx % 8]}/receipts",
                        new { currencyCode = CurrencyCode.IQD, amount = 5000m, referenceNumber = $"PRCP-{idx}", description = "Perf receipt" },
                        $"perf-conc-rcpt-{idx}-{Guid.NewGuid():N}");
                }
                else
                {
                    // 8 concurrent opposite-direction stock transfers
                    var pid = factory.ProductIds[2];
                    var fromW = idx % 2 == 0 ? wh0 : wh1;
                    var toW = idx % 2 == 0 ? wh1 : wh0;
                    r = await TradeCoreWebFactory.PostAuthorizedAsync(wc, wcsrf, "/api/v1/inventory/transfers",
                        new { productId = pid, fromWarehouseId = fromW, toWarehouseId = toW, quantity = 1m },
                        $"perf-conc-trf-{idx}-{Guid.NewGuid():N}");
                }
                sw.Stop();
                return (r.StatusCode, sw.Elapsed.TotalMilliseconds);
            }));
        }

        var concResults = await Task.WhenAll(tasks);
        concSw.Stop();

        var createdCount = concResults.Count(r => r.Status == HttpStatusCode.Created);
        var conflictCount = concResults.Count(r => r.Status == HttpStatusCode.Conflict);
        var serverErrCount = concResults.Count(r => (int)r.Status >= 500);
        concLatencies.AddRange(concResults.Select(r => r.Ms));
        concLatencies.Sort();

        Assert.Equal(0, serverErrCount);
        Assert.Equal(32, createdCount + conflictCount);

        Log("");
        Log($"Concurrent Financial Load (32 mixed mutations, 8 workers): Total=32, Created={createdCount}, Conflict={conflictCount}, Server5xx={serverErrCount}, Elapsed={concSw.Elapsed.TotalMilliseconds:F1}ms, Throughput={32.0 / concSw.Elapsed.TotalSeconds:F1} req/s, p95={Percentile(concLatencies, 95):F2}ms");

        // 3. Bounded Memory Stability Snapshot (Rule 14: explicitly bounded short run, no multi-hour extrapolation)
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var heapAfterMb = GC.GetTotalMemory(true) / (1024.0 * 1024.0);
        var wsAfterMb = Process.GetCurrentProcess().WorkingSet64 / (1024.0 * 1024.0);
        Log($"Bounded Memory Snapshot (167 measured requests, short-run only): ManagedHeap Before={heapBeforeMb:F2}MB After={heapAfterMb:F2}MB (Delta={heapAfterMb - heapBeforeMb:+0.00;-0.00}MB), WorkingSet Before={wsBeforeMb:F2}MB After={wsAfterMb:F2}MB");

        // 4. Direct SQL Server Ledger Reconciliation AFTER Concurrent Load (Rule 14)
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var tId = factory.PerfTenantId;

            var stockBalances = await db.StockBalances.IgnoreQueryFilters().Where(b => b.TenantId == tId).ToListAsync();
            var stockMoves = await db.StockMovements.IgnoreQueryFilters().Where(m => m.TenantId == tId).ToListAsync();
            var movesByKey = stockMoves.ToLookup(m => (m.ProductId, m.WarehouseId));

            foreach (var bal in stockBalances)
            {
                var moves = movesByKey[(bal.ProductId, bal.WarehouseId)];
                var sumIn = moves.Where(m => m.Type is MovementType.PurchaseIn or MovementType.TransferIn or MovementType.SalesReturnIn or MovementType.AdjustmentIn).Sum(m => m.Quantity);
                var sumOut = moves.Where(m => m.Type is MovementType.SaleOut or MovementType.TransferOut or MovementType.PurchaseVoidOut or MovementType.PurchaseReturnOut or MovementType.AdjustmentOut).Sum(m => m.Quantity);
                Assert.Equal(sumIn - sumOut, bal.Quantity);
                Assert.True(bal.Quantity >= 0m);
            }

            var custBalances = await db.CustomerCurrencyBalances.IgnoreQueryFilters().Where(b => b.TenantId == tId).ToListAsync();
            var custEntries = await db.CustomerLedgerEntries.IgnoreQueryFilters().Where(e => e.TenantId == tId).ToListAsync();
            var custByKey = custEntries.ToLookup(e => (e.CustomerId, e.CurrencyCode));
            foreach (var cb in custBalances)
            {
                var sum = custByKey[(cb.CustomerId, cb.CurrencyCode)].Sum(e => e.Debit - e.Credit);
                Assert.Equal(sum, cb.Balance);
            }

            var supBalances = await db.SupplierCurrencyBalances.IgnoreQueryFilters().Where(b => b.TenantId == tId).ToListAsync();
            var supEntries = await db.SupplierLedgerEntries.IgnoreQueryFilters().Where(e => e.TenantId == tId).ToListAsync();
            var supByKey = supEntries.ToLookup(e => (e.SupplierId, e.CurrencyCode));
            foreach (var sbRow in supBalances)
            {
                var sum = supByKey[(sbRow.SupplierId, sbRow.CurrencyCode)].Sum(e => e.Credit - e.Debit);
                Assert.Equal(sum, sbRow.Balance);
            }

            Log($"SQL Ledger Reconciliation: PASS (StockBalances={stockBalances.Count} rows, CustomerBalances={custBalances.Count} rows, SupplierBalances={supBalances.Count} rows — 0 discrepancies)");
        }

        var outPath = Environment.GetEnvironmentVariable("TRADECORE_PERF_OUT");
        if (!string.IsNullOrWhiteSpace(outPath))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath))!);
            await File.WriteAllTextAsync(outPath, sb.ToString(), Encoding.UTF8);
        }
    }
}
