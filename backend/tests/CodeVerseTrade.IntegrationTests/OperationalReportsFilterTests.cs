using System.Net;
using System.Net.Http.Json;
using CodeVerseTrade.Application.Abstractions;
using CodeVerseTrade.Application.Features.Reports;
using CodeVerseTrade.Domain.Entities;
using CodeVerseTrade.Domain.Enums;
using CodeVerseTrade.Infrastructure.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CodeVerseTrade.IntegrationTests;

public sealed class OperationalReportsFilterTests(TradeCoreWebFactory factory)
    : IClassFixture<TradeCoreWebFactory>
{
    [Fact]
    public async Task OperationalReports_DailyAndMonthlyFilters_IsolateSalesAndGrossProfitPerCurrency()
    {
        var (owner, csrf) = await factory.CreateAuthenticatedClientAsync(TradeCoreWebFactory.TenantAOwnerEmail);
        using var client = owner;

        var custRes = await TradeCoreWebFactory.PostAuthorizedAsync(client, csrf, "/api/v1/customers", new
        {
            name = $"Reports Filter Customer {Guid.NewGuid():N}"[..32],
            city = "Baghdad",
            iqdCreditLimit = 1000000m,
            usdCreditLimit = 5000m
        });
        Assert.Equal(HttpStatusCode.Created, custRes.StatusCode);
        var customerId = (await custRes.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>())
            .GetProperty("id").GetGuid();

        // Seed deterministic historical invoices in an isolated past month (2025-02 & 2025-01) so no other tests overlap
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var userId = await db.Users
                .Where(u => u.TenantId == factory.TenantAId)
                .Select(u => u.Id).FirstAsync();

            var suffix = Guid.NewGuid().ToString("N")[..6];
            db.SalesInvoices.AddRange(
                // 2025-02-10 Iraq local (09:00 UTC = 12:00 Iraq): IQD sale (100,000 sales, 70,000 COGS => 30,000 profit)
                new SalesInvoice
                {
                    Id = Guid.NewGuid(),
                    TenantId = factory.TenantAId,
                    InvoiceNumber = $"RPT-D1-{suffix}",
                    CustomerId = customerId,
                    WarehouseId = factory.TenantAWh1Id,
                    CurrencyCode = CurrencyCode.IQD,
                    InvoiceExchangeRate = 1m,
                    TotalAmount = 100000m,
                    PaidAmount = 100000m,
                    RemainingAmount = 0m,
                    TotalCostAtSale = 70000m,
                    IsReturned = false,
                    IdempotencyKey = $"rpt-d1-{suffix}",
                    CreatedByUserId = userId,
                    CreatedAtUtc = new DateTime(2025, 2, 10, 9, 0, 0, DateTimeKind.Utc)
                },
                // 2025-02-10 Iraq local: USD sale (500 sales, 350 COGS => 150 profit)
                new SalesInvoice
                {
                    Id = Guid.NewGuid(),
                    TenantId = factory.TenantAId,
                    InvoiceNumber = $"RPT-D2-{suffix}",
                    CustomerId = customerId,
                    WarehouseId = factory.TenantAWh1Id,
                    CurrencyCode = CurrencyCode.USD,
                    InvoiceExchangeRate = 1m,
                    TotalAmount = 500m,
                    PaidAmount = 500m,
                    RemainingAmount = 0m,
                    TotalCostAtSale = 350m,
                    IsReturned = false,
                    IdempotencyKey = $"rpt-d2-{suffix}",
                    CreatedByUserId = userId,
                    CreatedAtUtc = new DateTime(2025, 2, 10, 10, 0, 0, DateTimeKind.Utc)
                },
                // 2025-02-10 Iraq local: IQD returned invoice (40,000) -> excluded from net sales & profit
                new SalesInvoice
                {
                    Id = Guid.NewGuid(),
                    TenantId = factory.TenantAId,
                    InvoiceNumber = $"RPT-D3-{suffix}",
                    CustomerId = customerId,
                    WarehouseId = factory.TenantAWh1Id,
                    CurrencyCode = CurrencyCode.IQD,
                    InvoiceExchangeRate = 1m,
                    TotalAmount = 40000m,
                    PaidAmount = 0m,
                    RemainingAmount = 40000m,
                    TotalCostAtSale = 25000m,
                    IsReturned = true,
                    IdempotencyKey = $"rpt-d3-{suffix}",
                    CreatedByUserId = userId,
                    CreatedAtUtc = new DateTime(2025, 2, 10, 11, 0, 0, DateTimeKind.Utc)
                },
                // 2025-02-15 Iraq local (same month, different day): IQD sale (200,000 sales, 120,000 COGS => 80,000 profit)
                new SalesInvoice
                {
                    Id = Guid.NewGuid(),
                    TenantId = factory.TenantAId,
                    InvoiceNumber = $"RPT-M1-{suffix}",
                    CustomerId = customerId,
                    WarehouseId = factory.TenantAWh1Id,
                    CurrencyCode = CurrencyCode.IQD,
                    InvoiceExchangeRate = 1m,
                    TotalAmount = 200000m,
                    PaidAmount = 200000m,
                    RemainingAmount = 0m,
                    TotalCostAtSale = 120000m,
                    IsReturned = false,
                    IdempotencyKey = $"rpt-m1-{suffix}",
                    CreatedByUserId = userId,
                    CreatedAtUtc = new DateTime(2025, 2, 15, 9, 0, 0, DateTimeKind.Utc)
                },
                // 2025-01-20 Iraq local (different month): USD sale (900) -> excluded from 2025-02 monthly
                new SalesInvoice
                {
                    Id = Guid.NewGuid(),
                    TenantId = factory.TenantAId,
                    InvoiceNumber = $"RPT-P1-{suffix}",
                    CustomerId = customerId,
                    WarehouseId = factory.TenantAWh1Id,
                    CurrencyCode = CurrencyCode.USD,
                    InvoiceExchangeRate = 1m,
                    TotalAmount = 900m,
                    PaidAmount = 900m,
                    RemainingAmount = 0m,
                    TotalCostAtSale = 600m,
                    IsReturned = false,
                    IdempotencyKey = $"rpt-p1-{suffix}",
                    CreatedByUserId = userId,
                    CreatedAtUtc = new DateTime(2025, 1, 20, 9, 0, 0, DateTimeKind.Utc)
                });
            await db.SaveChangesAsync();
        }

        // Daily filter: 2025-02-10
        var daily = (await client.GetFromJsonAsync<OperationalReportsDto>(
            "/api/v1/reports/operational?salesPeriod=daily&date=2025-02-10",
            TradeCoreWebFactory.JsonOptions))!;

        Assert.Equal("daily", daily.SalesProfitPeriod);
        Assert.Equal("2025-02-10", daily.SalesProfitReferenceDate);
        Assert.Equal(2, daily.SalesProfitIqd.InvoiceCount);
        Assert.Equal(140000m, daily.SalesProfitIqd.GrossSales);
        Assert.Equal(40000m, daily.SalesProfitIqd.ReturnsTotal);
        Assert.Equal(100000m, daily.SalesProfitIqd.NetSales);
        Assert.Equal(70000m, daily.SalesProfitIqd.EstimatedCogs);
        Assert.Equal(30000m, daily.SalesProfitIqd.EstimatedGrossProfit);

        Assert.Equal(1, daily.SalesProfitUsd.InvoiceCount);
        Assert.Equal(500m, daily.SalesProfitUsd.NetSales);
        Assert.Equal(350m, daily.SalesProfitUsd.EstimatedCogs);
        Assert.Equal(150m, daily.SalesProfitUsd.EstimatedGrossProfit);

        // Monthly filter: 2025-02
        var monthly = (await client.GetFromJsonAsync<OperationalReportsDto>(
            "/api/v1/reports/operational?salesPeriod=monthly&date=2025-02",
            TradeCoreWebFactory.JsonOptions))!;

        Assert.Equal("monthly", monthly.SalesProfitPeriod);
        Assert.Equal("2025-02", monthly.SalesProfitReferenceDate);
        Assert.Equal(3, monthly.SalesProfitIqd.InvoiceCount);
        Assert.Equal(300000m, monthly.SalesProfitIqd.NetSales);
        Assert.Equal(190000m, monthly.SalesProfitIqd.EstimatedCogs);
        Assert.Equal(110000m, monthly.SalesProfitIqd.EstimatedGrossProfit);

        Assert.Equal(1, monthly.SalesProfitUsd.InvoiceCount);
        Assert.Equal(500m, monthly.SalesProfitUsd.NetSales);
        Assert.Equal(150m, monthly.SalesProfitUsd.EstimatedGrossProfit);

        // Invalid period and date return 400
        using var badPeriod = await client.GetAsync("/api/v1/reports/operational?salesPeriod=yearly");
        Assert.Equal(HttpStatusCode.BadRequest, badPeriod.StatusCode);

        using var badDate = await client.GetAsync("/api/v1/reports/operational?salesPeriod=daily&date=not-a-date");
        Assert.Equal(HttpStatusCode.BadRequest, badDate.StatusCode);

        using var earliestDay = await client.GetAsync("/api/v1/reports/operational?salesPeriod=daily&date=0001-01-01");
        using var earliestMonth = await client.GetAsync("/api/v1/reports/operational?salesPeriod=monthly&date=0001-01");
        using var latestDay = await client.GetAsync("/api/v1/reports/operational?salesPeriod=daily&date=9999-12-31");
        using var latestMonth = await client.GetAsync("/api/v1/reports/operational?salesPeriod=monthly&date=9999-12");
        Assert.Equal(HttpStatusCode.BadRequest, earliestDay.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, earliestMonth.StatusCode);
        Assert.Equal(HttpStatusCode.OK, latestDay.StatusCode);
        Assert.Equal(HttpStatusCode.OK, latestMonth.StatusCode);
    }

    [Fact]
    public async Task StocktakeBookRowVersionMigration_UpgradesExistingDatabaseAndPreservesLegacyLine()
    {
        var dbName = $"CodeVerseTrade_MigCheck_{Guid.NewGuid():N}"[..36];
        var connStr = $"Server=(localdb)\\MSSQLLocalDB;Database={dbName};Trusted_Connection=True;TrustServerCertificate=True;";

        try
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlServer(connStr)
                .Options;

            using var scope = factory.Services.CreateScope();
            var tenantContext = scope.ServiceProvider.GetRequiredService<ITenantContext>();
            await using var db = new AppDbContext(options, tenantContext);
            const string baseline = "20261207122245_AddPerformanceIndexes";
            const string upgrade = "20261208120000_AddStocktakeBookRowVersion";
            await db.Database.MigrateAsync(baseline);
            Assert.Equal(baseline, (await db.Database.GetAppliedMigrationsAsync()).Last());

            var now = DateTime.UtcNow;
            var tenantId = Guid.NewGuid();
            var warehouseId = Guid.NewGuid();
            var productId = Guid.NewGuid();
            var sessionId = Guid.NewGuid();
            var lineId = Guid.NewGuid();
            db.Tenants.Add(new Tenant { Id = tenantId, Name = "Upgrade tenant", CreatedAtUtc = now });
            db.Warehouses.Add(new Warehouse { Id = warehouseId, TenantId = tenantId, Name = "Upgrade warehouse" });
            db.Products.Add(new Product { Id = productId, TenantId = tenantId, Name = "Upgrade product", Sku = "UPGRADE", CreatedAtUtc = now });
            db.StocktakeSessions.Add(new StocktakeSession
            {
                Id = sessionId,
                TenantId = tenantId,
                WarehouseId = warehouseId,
                CreatedByUserId = Guid.NewGuid(),
                CreatedAtUtc = now
            });
            await db.SaveChangesAsync();
            // Insert using the old schema, which does not have BookRowVersion.
            Assert.Equal(1, await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO StocktakeLines
                    (Id, TenantId, StocktakeSessionId, ProductId, BookQuantity, CountedQuantity, VarianceQuantity)
                VALUES ({lineId}, {tenantId}, {sessionId}, {productId}, 10.125, 9.250, -0.875)
                """));

            await db.Database.MigrateAsync();
            await db.Database.MigrateAsync();
            Assert.Empty(await db.Database.GetPendingMigrationsAsync());
            Assert.Contains(upgrade, await db.Database.GetAppliedMigrationsAsync());

            var line = await db.StocktakeLines.IgnoreQueryFilters().AsNoTracking().SingleAsync(x => x.Id == lineId);
            Assert.Equal(tenantId, line.TenantId);
            Assert.Equal(sessionId, line.StocktakeSessionId);
            Assert.Equal(productId, line.ProductId);
            Assert.Equal(10.125m, line.BookQuantity);
            Assert.Equal(9.250m, line.CountedQuantity);
            Assert.Equal(-0.875m, line.VarianceQuantity);
            Assert.Null(line.BookRowVersion);

            await using var sql = new SqlConnection(connStr);
            await sql.OpenAsync();

            using var migCmd = new SqlCommand(
                "SELECT COUNT(*) FROM [__EFMigrationsHistory] WHERE [MigrationId] = '20261208120000_AddStocktakeBookRowVersion'",
                sql);
            Assert.Equal(1, (int)(await migCmd.ExecuteScalarAsync())!);

            using var colCmd = new SqlCommand("""
                SELECT DATA_TYPE, CHARACTER_MAXIMUM_LENGTH, IS_NULLABLE
                FROM INFORMATION_SCHEMA.COLUMNS
                WHERE TABLE_NAME = 'StocktakeLines' AND COLUMN_NAME = 'BookRowVersion'
                """, sql);
            await using var reader = await colCmd.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            Assert.Equal("varbinary", reader.GetString(0));
            Assert.Equal(8, reader.GetInt32(1));
            Assert.Equal("YES", reader.GetString(2));
        }
        finally
        {
            await using var master = new SqlConnection(
                "Server=(localdb)\\MSSQLLocalDB;Database=master;Trusted_Connection=True;TrustServerCertificate=True;");
            await master.OpenAsync();
            using var drop = new SqlCommand($"""
                IF DB_ID('{dbName}') IS NOT NULL
                BEGIN
                    ALTER DATABASE [{dbName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                    DROP DATABASE [{dbName}];
                END
                """, master);
            await drop.ExecuteNonQueryAsync();
        }
    }
}
