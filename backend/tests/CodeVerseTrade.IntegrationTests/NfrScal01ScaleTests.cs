using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.Data.SqlClient;
using Xunit;
using Xunit.Abstractions;

namespace CodeVerseTrade.IntegrationTests;

/// <summary>
/// NFR-SCAL-01 Exact Target Dataset Scale Benchmark:
/// - 10,000 Products (+ 10,000 ProductCosts + 20,000 StockBalances)
/// - 100,000 StockMovements
/// - 50,000 CustomerLedgerEntries (across 500 Customers + 1,000 CustomerCurrencyBalances)
/// - 5,000 SalesInvoices
/// Measures pure SQL latency (DATEDIFF_BIG MICROSECOND) + SET STATISTICS IO ON separately from HTTP latency.
/// </summary>
[Trait("Category", "NfrScal01")]
public sealed class NfrScal01ScaleTests(TradeCoreWebFactory factory, ITestOutputHelper output)
    : IClassFixture<TradeCoreWebFactory>
{
    private const int ProductCount = 10_000;
    private const int MovementCount = 100_000;
    private const int CustomerCount = 500;
    private const int LedgerPerCustomer = 100; // 500 * 100 = 50,000
    private const int SalesInvoiceCount = 5_000;

    [Fact]
    public async Task NfrScal01_ExactTargetScale_IndexedSqlQueriesStayUnder100msP95()
    {
        var baseUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var productIds = new Guid[ProductCount];
        var customerIds = new Guid[CustomerCount];
        for (var i = 0; i < ProductCount; i++) productIds[i] = Guid.NewGuid();
        for (var i = 0; i < CustomerCount; i++) customerIds[i] = Guid.NewGuid();

        await using var conn = new SqlConnection(factory.ConnectionString);
        await conn.OpenAsync();

        var seedSw = Stopwatch.StartNew();
        await BulkInsertProductsAsync(conn, productIds, baseUtc);
        await BulkInsertProductCostsAsync(conn, productIds, baseUtc);
        await BulkInsertStockBalancesAsync(conn, productIds, baseUtc);
        await BulkInsertStockMovementsAsync(conn, productIds, baseUtc);
        await BulkInsertCustomersAsync(conn, customerIds, baseUtc);
        await BulkInsertCustomerBalancesAsync(conn, customerIds, baseUtc);
        await BulkInsertCustomerLedgerEntriesAsync(conn, customerIds, baseUtc);
        await BulkInsertSalesInvoicesAsync(conn, customerIds, baseUtc);

        await using (var statCmd = conn.CreateCommand())
        {
            statCmd.CommandText = @"
                UPDATE STATISTICS [dbo].[Products];
                UPDATE STATISTICS [dbo].[ProductCosts];
                UPDATE STATISTICS [dbo].[StockBalances];
                UPDATE STATISTICS [dbo].[StockMovements];
                UPDATE STATISTICS [dbo].[Customers];
                UPDATE STATISTICS [dbo].[CustomerCurrencyBalances];
                UPDATE STATISTICS [dbo].[CustomerLedgerEntries];
                UPDATE STATISTICS [dbo].[SalesInvoices];";
            await statCmd.ExecuteNonQueryAsync();
        }
        seedSw.Stop();

        // Pre-flight row count verification (Rule 14)
        var actualProducts = await CountForTenantAsync(conn, "Products", factory.TenantAId);
        var actualMovements = await CountForTenantAsync(conn, "StockMovements", factory.TenantAId);
        var actualLedger = await CountForTenantAsync(conn, "CustomerLedgerEntries", factory.TenantAId);
        var actualInvoices = await CountForTenantAsync(conn, "SalesInvoices", factory.TenantAId);

        Assert.Equal(ProductCount, actualProducts);
        Assert.Equal(MovementCount, actualMovements);
        Assert.Equal(CustomerCount * LedgerPerCustomer, actualLedger);
        Assert.Equal(SalesInvoiceCount, actualInvoices);

        var targetProductId = productIds[ProductCount / 2];
        var targetCustomerId = customerIds[CustomerCount / 2];
        var targetBarcode = $"6289{(ProductCount / 2):D8}";

        var sqlReports = new List<SqlQueryBenchmarkResult>
        {
            await BenchmarkSqlQueryAsync(
                conn,
                "1. StockBalance lookup (UX_StockBalances_Tenant_Product_Warehouse)",
                @"SELECT [Id], [Quantity]
                  FROM [dbo].[StockBalances]
                  WHERE [TenantId] = @tid AND [ProductId] = @pid AND [WarehouseId] = @wid;",
                cmd =>
                {
                    cmd.Parameters.AddWithValue("@tid", factory.TenantAId);
                    cmd.Parameters.AddWithValue("@pid", targetProductId);
                    cmd.Parameters.AddWithValue("@wid", factory.TenantAWh1Id);
                }),
            await BenchmarkSqlQueryAsync(
                conn,
                "2. Paginated StockMovements (IX_StockMovements_Tenant_CreatedAtUtc, page 1 x 50)",
                @"SELECT [Id], [ProductId], [WarehouseId], [Type], [Quantity], [ReferenceNumber], [CreatedAtUtc]
                  FROM [dbo].[StockMovements]
                  WHERE [TenantId] = @tid
                  ORDER BY [CreatedAtUtc] DESC
                  OFFSET 0 ROWS FETCH NEXT 50 ROWS ONLY;",
                cmd => cmd.Parameters.AddWithValue("@tid", factory.TenantAId)),
            await BenchmarkSqlQueryAsync(
                conn,
                "3. Customer Statement (IX_CustomerLedgerEntries_TenantId_CustomerId_CurrencyCode_CreatedAtUtc)",
                @"SELECT [Id], [CreatedAtUtc], [ReferenceNumber], [Description], [Debit], [Credit], [RunningBalance]
                  FROM [dbo].[CustomerLedgerEntries]
                  WHERE [TenantId] = @tid AND [CustomerId] = @cid AND [CurrencyCode] = 0
                  ORDER BY [CreatedAtUtc];",
                cmd =>
                {
                    cmd.Parameters.AddWithValue("@tid", factory.TenantAId);
                    cmd.Parameters.AddWithValue("@cid", targetCustomerId);
                }),
            await BenchmarkSqlQueryAsync(
                conn,
                "4. Barcode Lookup (UX_Products_Tenant_Barcode)",
                @"SELECT [Id], [Sku], [Barcode], [Name], [IqdPrice], [UsdPrice]
                  FROM [dbo].[Products]
                  WHERE [TenantId] = @tid AND [Barcode] = @bc;",
                cmd =>
                {
                    cmd.Parameters.AddWithValue("@tid", factory.TenantAId);
                    cmd.Parameters.AddWithValue("@bc", targetBarcode);
                }),
            await BenchmarkSqlQueryAsync(
                conn,
                "5. Paginated SalesInvoices (IX_SalesInvoices_Tenant_CreatedAtUtc, page 1 x 50)",
                @"SELECT [Id], [InvoiceNumber], [CustomerId], [WarehouseId], [CurrencyCode], [TotalAmount], [PaidAmount], [RemainingAmount], [IsReturned], [CreatedAtUtc]
                  FROM [dbo].[SalesInvoices]
                  WHERE [TenantId] = @tid
                  ORDER BY [CreatedAtUtc] DESC
                  OFFSET 0 ROWS FETCH NEXT 50 ROWS ONLY;",
                cmd => cmd.Parameters.AddWithValue("@tid", factory.TenantAId)),
        };

        // Measure end-to-end HTTP latency on the exact same 10k/100k/50k database
        var (client, _) = await factory.CreateAuthenticatedClientAsync(TradeCoreWebFactory.TenantAOwnerEmail);
        var httpSalesP95 = await BenchmarkHttpGetAsync(client, "/api/v1/sales-invoices?page=1&pageSize=50", 10);
        var httpStmtP95 = await BenchmarkHttpGetAsync(client, $"/api/v1/customers/{targetCustomerId}/statement?currency=IQD", 10);

        var sb = new StringBuilder();
        sb.AppendLine("=== TradeCore NFR-SCAL-01 Exact Target Scale Evidence ===");
        sb.AppendLine($"Seeded Rows (Pre-Flight Verified): Products={actualProducts:N0}, StockMovements={actualMovements:N0}, CustomerLedgerEntries={actualLedger:N0}, SalesInvoices={actualInvoices:N0}");
        sb.AppendLine($"SqlBulkCopy + UPDATE STATISTICS Elapsed: {seedSw.Elapsed.TotalSeconds:F2}s");
        sb.AppendLine();
        sb.AppendLine("Pure SQL Server Query Timings (DATEDIFF_BIG MICROSECOND, 3 warmup + 25 timed iterations, SET STATISTICS IO ON):");
        foreach (var r in sqlReports)
        {
            sb.AppendLine($"- {r.Name}");
            sb.AppendLine($"  P50={r.P50Ms:F3} ms | P95={r.P95Ms:F3} ms | Max={r.MaxMs:F3} ms | Threshold<=100.000 ms => {(r.P95Ms <= 100.0 ? "PASS" : "FAIL")}");
            foreach (var ioLine in r.StatisticsIoLines)
                sb.AppendLine($"  IO: {ioLine}");
        }
        sb.AppendLine();
        sb.AppendLine("HTTP Endpoint Timings on 10k/100k/50k DB (10 timed requests after 1 warmup):");
        sb.AppendLine($"- GET /api/v1/sales-invoices?page=1&pageSize=50 : P95={httpSalesP95:F2} ms");
        sb.AppendLine($"- GET /api/v1/customers/{{id}}/statement?currency=IQD : P95={httpStmtP95:F2} ms");

        var reportText = sb.ToString();
        output.WriteLine(reportText);
        WriteEvidenceFileIfRepoFound(reportText);

        foreach (var r in sqlReports)
        {
            Assert.True(r.P95Ms <= 100.0, $"NFR-SCAL-01 SQL P95 exceeded 100ms for '{r.Name}': {r.P95Ms:F3} ms");
        }
    }

    private async Task BulkInsertProductsAsync(SqlConnection conn, Guid[] productIds, DateTime baseUtc)
    {
        using var table = new DataTable();
        table.Columns.Add("Id", typeof(Guid));
        table.Columns.Add("TenantId", typeof(Guid));
        table.Columns.Add("Sku", typeof(string));
        table.Columns.Add("Barcode", typeof(string));
        table.Columns.Add("Name", typeof(string));
        table.Columns.Add("Uom", typeof(string));
        table.Columns.Add("IqdPrice", typeof(decimal));
        table.Columns.Add("UsdPrice", typeof(decimal));
        table.Columns.Add("ReorderLevel", typeof(decimal));
        table.Columns.Add("IsArchived", typeof(bool));
        table.Columns.Add("CreatedAtUtc", typeof(DateTime));

        for (var i = 0; i < productIds.Length; i++)
        {
            table.Rows.Add(
                productIds[i],
                factory.TenantAId,
                $"SCAL-SKU-{i:D6}",
                $"6289{i:D8}",
                $"Scale Product {i}",
                "Carton",
                15000m,
                10.00m,
                10m,
                false,
                baseUtc.AddSeconds(i));
        }

        await WriteBulkAsync(conn, "dbo.Products", table);
    }

    private async Task BulkInsertProductCostsAsync(SqlConnection conn, Guid[] productIds, DateTime baseUtc)
    {
        using var table = new DataTable();
        table.Columns.Add("Id", typeof(Guid));
        table.Columns.Add("TenantId", typeof(Guid));
        table.Columns.Add("ProductId", typeof(Guid));
        table.Columns.Add("CostCurrencyCode", typeof(int));
        table.Columns.Add("AverageUnitCost", typeof(decimal));
        table.Columns.Add("UpdatedAtUtc", typeof(DateTime));

        for (var i = 0; i < productIds.Length; i++)
        {
            table.Rows.Add(Guid.NewGuid(), factory.TenantAId, productIds[i], 0, 10000m, baseUtc);
        }

        await WriteBulkAsync(conn, "dbo.ProductCosts", table);
    }

    private async Task BulkInsertStockBalancesAsync(SqlConnection conn, Guid[] productIds, DateTime baseUtc)
    {
        using var table = new DataTable();
        table.Columns.Add("Id", typeof(Guid));
        table.Columns.Add("TenantId", typeof(Guid));
        table.Columns.Add("ProductId", typeof(Guid));
        table.Columns.Add("WarehouseId", typeof(Guid));
        table.Columns.Add("Quantity", typeof(decimal));
        table.Columns.Add("UpdatedAtUtc", typeof(DateTime));

        for (var i = 0; i < productIds.Length; i++)
        {
            table.Rows.Add(Guid.NewGuid(), factory.TenantAId, productIds[i], factory.TenantAWh1Id, 100m, baseUtc);
            table.Rows.Add(Guid.NewGuid(), factory.TenantAId, productIds[i], factory.TenantAWh2Id, 50m, baseUtc);
        }

        await WriteBulkAsync(conn, "dbo.StockBalances", table);
    }

    private async Task BulkInsertStockMovementsAsync(SqlConnection conn, Guid[] productIds, DateTime baseUtc)
    {
        using var table = new DataTable();
        table.Columns.Add("Id", typeof(Guid));
        table.Columns.Add("TenantId", typeof(Guid));
        table.Columns.Add("ProductId", typeof(Guid));
        table.Columns.Add("WarehouseId", typeof(Guid));
        table.Columns.Add("Type", typeof(int));
        table.Columns.Add("Quantity", typeof(decimal));
        table.Columns.Add("UnitCostSnapshot", typeof(decimal));
        table.Columns.Add("ReferenceNumber", typeof(string));
        table.Columns.Add("TransferId", typeof(Guid));
        table.Columns.Add("RelatedEntityId", typeof(Guid));
        table.Columns.Add("IdempotencyKey", typeof(string));
        table.Columns.Add("CreatedByUserId", typeof(Guid));
        table.Columns.Add("CreatedAtUtc", typeof(DateTime));

        for (var i = 0; i < MovementCount; i++)
        {
            var prodId = productIds[i % productIds.Length];
            var whId = (i % 2 == 0) ? factory.TenantAWh1Id : factory.TenantAWh2Id;
            table.Rows.Add(
                Guid.NewGuid(),
                factory.TenantAId,
                prodId,
                whId,
                0,
                5m,
                10000m,
                $"MOV-{i:D7}",
                DBNull.Value,
                DBNull.Value,
                DBNull.Value,
                factory.TenantAOwnerId,
                baseUtc.AddSeconds(i));
        }

        await WriteBulkAsync(conn, "dbo.StockMovements", table);
    }

    private async Task BulkInsertCustomersAsync(SqlConnection conn, Guid[] customerIds, DateTime baseUtc)
    {
        using var table = new DataTable();
        table.Columns.Add("Id", typeof(Guid));
        table.Columns.Add("TenantId", typeof(Guid));
        table.Columns.Add("Name", typeof(string));
        table.Columns.Add("City", typeof(string));
        table.Columns.Add("IqdCreditLimit", typeof(decimal));
        table.Columns.Add("UsdCreditLimit", typeof(decimal));
        table.Columns.Add("IsActive", typeof(bool));
        table.Columns.Add("CreatedAtUtc", typeof(DateTime));

        for (var i = 0; i < customerIds.Length; i++)
        {
            table.Rows.Add(customerIds[i], factory.TenantAId, $"Scale Customer {i}", "Baghdad", 5000000m, 3000m, true, baseUtc);
        }

        await WriteBulkAsync(conn, "dbo.Customers", table);
    }

    private async Task BulkInsertCustomerBalancesAsync(SqlConnection conn, Guid[] customerIds, DateTime baseUtc)
    {
        using var table = new DataTable();
        table.Columns.Add("Id", typeof(Guid));
        table.Columns.Add("TenantId", typeof(Guid));
        table.Columns.Add("CustomerId", typeof(Guid));
        table.Columns.Add("CurrencyCode", typeof(int));
        table.Columns.Add("Balance", typeof(decimal));
        table.Columns.Add("UpdatedAtUtc", typeof(DateTime));

        for (var i = 0; i < customerIds.Length; i++)
        {
            table.Rows.Add(Guid.NewGuid(), factory.TenantAId, customerIds[i], 0, 100000m, baseUtc);
            table.Rows.Add(Guid.NewGuid(), factory.TenantAId, customerIds[i], 1, 0m, baseUtc);
        }

        await WriteBulkAsync(conn, "dbo.CustomerCurrencyBalances", table);
    }

    private async Task BulkInsertCustomerLedgerEntriesAsync(SqlConnection conn, Guid[] customerIds, DateTime baseUtc)
    {
        using var table = new DataTable();
        table.Columns.Add("Id", typeof(Guid));
        table.Columns.Add("TenantId", typeof(Guid));
        table.Columns.Add("CustomerId", typeof(Guid));
        table.Columns.Add("CurrencyCode", typeof(int));
        table.Columns.Add("ReferenceNumber", typeof(string));
        table.Columns.Add("Description", typeof(string));
        table.Columns.Add("Debit", typeof(decimal));
        table.Columns.Add("Credit", typeof(decimal));
        table.Columns.Add("RunningBalance", typeof(decimal));
        table.Columns.Add("IdempotencyKey", typeof(string));
        table.Columns.Add("CreatedByUserId", typeof(Guid));
        table.Columns.Add("CreatedAtUtc", typeof(DateTime));

        var seq = 0;
        for (var c = 0; c < customerIds.Length; c++)
        {
            for (var k = 0; k < LedgerPerCustomer; k++)
            {
                seq++;
                table.Rows.Add(
                    Guid.NewGuid(),
                    factory.TenantAId,
                    customerIds[c],
                    0,
                    $"LED-{seq:D6}",
                    $"Ledger entry {k + 1}",
                    1000m,
                    0m,
                    (k + 1) * 1000m,
                    DBNull.Value,
                    factory.TenantAOwnerId,
                    baseUtc.AddSeconds(seq));
            }
        }

        await WriteBulkAsync(conn, "dbo.CustomerLedgerEntries", table);
    }

    private async Task BulkInsertSalesInvoicesAsync(SqlConnection conn, Guid[] customerIds, DateTime baseUtc)
    {
        using var table = new DataTable();
        table.Columns.Add("Id", typeof(Guid));
        table.Columns.Add("TenantId", typeof(Guid));
        table.Columns.Add("InvoiceNumber", typeof(string));
        table.Columns.Add("CustomerId", typeof(Guid));
        table.Columns.Add("WarehouseId", typeof(Guid));
        table.Columns.Add("CurrencyCode", typeof(int));
        table.Columns.Add("InvoiceExchangeRate", typeof(decimal));
        table.Columns.Add("TotalAmount", typeof(decimal));
        table.Columns.Add("PaidAmount", typeof(decimal));
        table.Columns.Add("RemainingAmount", typeof(decimal));
        table.Columns.Add("TotalCostAtSale", typeof(decimal));
        table.Columns.Add("CreditOverrideApproved", typeof(bool));
        table.Columns.Add("CreditOverrideApprovedByUserId", typeof(Guid));
        table.Columns.Add("IsReturned", typeof(bool));
        table.Columns.Add("IdempotencyKey", typeof(string));
        table.Columns.Add("CreatedByUserId", typeof(Guid));
        table.Columns.Add("CreatedAtUtc", typeof(DateTime));

        for (var i = 0; i < SalesInvoiceCount; i++)
        {
            table.Rows.Add(
                Guid.NewGuid(),
                factory.TenantAId,
                $"SCAL-INV-{i:D6}",
                customerIds[i % customerIds.Length],
                factory.TenantAWh1Id,
                0,
                1m,
                30000m,
                30000m,
                0m,
                20000m,
                false,
                DBNull.Value,
                false,
                $"scal-inv-idem-{i}",
                factory.TenantAOwnerId,
                baseUtc.AddSeconds(i));
        }

        await WriteBulkAsync(conn, "dbo.SalesInvoices", table);
    }

    private static async Task WriteBulkAsync(SqlConnection conn, string destinationTable, DataTable table)
    {
        using var bulk = new SqlBulkCopy(conn)
        {
            DestinationTableName = destinationTable,
            BatchSize = 10_000,
            BulkCopyTimeout = 120
        };
        foreach (DataColumn col in table.Columns)
            bulk.ColumnMappings.Add(col.ColumnName, col.ColumnName);
        await bulk.WriteToServerAsync(table);
    }

    private static async Task<int> CountForTenantAsync(SqlConnection conn, string tableName, Guid tenantId)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT COUNT(*) FROM [dbo].[{tableName}] WHERE [TenantId] = @tid";
        cmd.Parameters.AddWithValue("@tid", tenantId);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(), CultureInfo.InvariantCulture);
    }

    private sealed record SqlQueryBenchmarkResult(
        string Name,
        double P50Ms,
        double P95Ms,
        double MaxMs,
        IReadOnlyList<string> StatisticsIoLines);

    private static async Task<SqlQueryBenchmarkResult> BenchmarkSqlQueryAsync(
        SqlConnection conn,
        string name,
        string innerSql,
        Action<SqlCommand> configureParameters)
    {
        var ioLines = new List<string>();
        void OnInfo(object _, SqlInfoMessageEventArgs e)
        {
            foreach (SqlError err in e.Errors)
            {
                if (err.Message.Contains("Table '", StringComparison.OrdinalIgnoreCase))
                    ioLines.Add(err.Message.Trim());
            }
        }

        var wrappedSql = $@"
            DECLARE @t0 DATETIME2(7) = SYSUTCDATETIME();
            {innerSql}
            SELECT DATEDIFF_BIG(MICROSECOND, @t0, SYSUTCDATETIME()) AS ElapsedUs;";

        // Warmup (3 runs)
        for (var w = 0; w < 3; w++)
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = wrappedSql;
            configureParameters(cmd);
            await using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.NextResultAsync()) { }
        }

        var timingsMs = new List<double>(25);
        for (var i = 0; i < 25; i++)
        {
            var captureIo = i == 0;
            if (captureIo)
            {
                conn.InfoMessage += OnInfo;
                await using var ioOn = conn.CreateCommand();
                ioOn.CommandText = "SET STATISTICS IO ON;";
                await ioOn.ExecuteNonQueryAsync();
            }

            try
            {
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = wrappedSql;
                configureParameters(cmd);
                await using var reader = await cmd.ExecuteReaderAsync();
                while (await reader.ReadAsync()) { }
                Assert.True(await reader.NextResultAsync(), "Expected ElapsedUs result set");
                Assert.True(await reader.ReadAsync(), "Expected ElapsedUs row");
                var elapsedUs = reader.GetInt64(0);
                timingsMs.Add(elapsedUs / 1000.0);
            }
            finally
            {
                if (captureIo)
                {
                    await using var ioOff = conn.CreateCommand();
                    ioOff.CommandText = "SET STATISTICS IO OFF;";
                    await ioOff.ExecuteNonQueryAsync();
                    conn.InfoMessage -= OnInfo;
                }
            }
        }

        timingsMs.Sort();
        var p50 = timingsMs[timingsMs.Count / 2];
        var p95Idx = Math.Clamp((int)Math.Ceiling(timingsMs.Count * 0.95) - 1, 0, timingsMs.Count - 1);
        var p95 = timingsMs[p95Idx];
        var max = timingsMs[^1];
        return new SqlQueryBenchmarkResult(name, p50, p95, max, ioLines);
    }

    private static async Task<double> BenchmarkHttpGetAsync(HttpClient client, string url, int iterations)
    {
        var warm = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, warm.StatusCode);

        var timingsMs = new List<double>(iterations);
        for (var i = 0; i < iterations; i++)
        {
            var sw = Stopwatch.StartNew();
            var resp = await client.GetAsync(url);
            sw.Stop();
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            timingsMs.Add(sw.Elapsed.TotalMilliseconds);
        }

        timingsMs.Sort();
        var p95Idx = Math.Clamp((int)Math.Ceiling(timingsMs.Count * 0.95) - 1, 0, timingsMs.Count - 1);
        return timingsMs[p95Idx];
    }

    private static void WriteEvidenceFileIfRepoFound(string content)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var docsQuality = Path.Combine(dir.FullName, "docs", "projects", "codeverse-trade", "05-quality");
            if (Directory.Exists(docsQuality))
            {
                File.WriteAllText(
                    Path.Combine(docsQuality, "gate7-nfr-scal-01-evidence.txt"),
                    content,
                    new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                return;
            }
            dir = dir.Parent;
        }
    }
}
