using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CodeVerseTrade.Application.Abstractions;
using CodeVerseTrade.Application.Features.Products;
using CodeVerseTrade.Application.Features.Products.CreateProduct;
using CodeVerseTrade.Application.Features.Purchases.CreatePurchaseInvoice;
using CodeVerseTrade.Domain.Enums;
using CodeVerseTrade.Infrastructure.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CodeVerseTrade.IntegrationTests;

public sealed class PurchaseReversalAndCreditNoteTests(TradeCoreWebFactory factory)
    : IClassFixture<TradeCoreWebFactory>
{
    [Fact]
    public async Task DirectVoid_UnpaidPurchase_RestoresExactPreReceiptMwac_WithoutRoundingDrift()
    {
        var (client, csrf) = await factory.CreateAuthenticatedClientAsync(TradeCoreWebFactory.TenantAOwnerEmail);
        using var owner = client;
        var (product, supplier) = await CreateProductAndSupplierAsync(owner, csrf);

        // First purchase: 3 units @ 10,000 -> MWAC = 10,000.0000
        await PurchaseAsync(owner, csrf, product, supplier, 3m, 10000m, 0m);
        // Second unpaid purchase: 7 units @ 10,001 -> MWAC = 100,007 / 10 = 10,000.7000;
        // third unpaid purchase: 3 units @ 10,002 -> MWAC = 130,013 / 13 = 10,001.0000 (or repeating fraction with 11 units)
        var pDrift = await PurchaseAsync(owner, csrf, product, supplier, 4m, 10001m, 0m);
        // 3*10000 + 4*10001 = 70004 / 7 = 10000.571428... -> rounded to 10000.5714 (rounding drift if reversed algebraically!)

        using var voidRes = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf,
            $"/api/v1/purchase-invoices/{pDrift.Id}/void", null, NewKey());
        Assert.Equal(HttpStatusCode.OK, voidRes.StatusCode);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var cost = await db.ProductCosts.IgnoreQueryFilters().SingleAsync(c => c.ProductId == product);
        var stock = await db.StockBalances.IgnoreQueryFilters()
            .Where(b => b.ProductId == product && b.WarehouseId == factory.TenantAWh1Id)
            .Select(b => b.Quantity).SingleAsync();
        var supBal = await db.SupplierCurrencyBalances.IgnoreQueryFilters()
            .Where(b => b.SupplierId == supplier && b.CurrencyCode == CurrencyCode.IQD)
            .Select(b => b.Balance).SingleAsync();

        // Exact snapshot restored (10,000.0000), zero rounding drift
        Assert.Equal(10000m, cost.AverageUnitCost);
        Assert.Equal(3m, stock);
        Assert.Equal(30000m, supBal);
    }

    [Fact]
    public async Task DirectVoid_FailsClosedWithUnchangedState_ForPaidPartiallyPaidLaterPaymentLegacyAndPostReceiptChange()
    {
        var (client, csrf) = await factory.CreateAuthenticatedClientAsync(TradeCoreWebFactory.TenantAOwnerEmail);
        using var owner = client;

        // 1. Fully paid purchase -> 409 Conflict, state unchanged
        var (p1, s1) = await CreateProductAndSupplierAsync(owner, csrf);
        var paidPur = await PurchaseAsync(owner, csrf, p1, s1, 5m, 10000m, 50000m);
        using (var res = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf,
            $"/api/v1/purchase-invoices/{paidPur.Id}/void", null, NewKey()))
        {
            Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
        }

        // 2. Partially paid purchase -> 409 Conflict, state unchanged
        var (p2, s2) = await CreateProductAndSupplierAsync(owner, csrf);
        var partialPur = await PurchaseAsync(owner, csrf, p2, s2, 5m, 10000m, 20000m);
        using (var res = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf,
            $"/api/v1/purchase-invoices/{partialPur.Id}/void", null, NewKey()))
        {
            Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
        }

        // 3. Unpaid purchase followed by later unallocated supplier payment -> 409 Conflict, state unchanged
        var (p3, s3) = await CreateProductAndSupplierAsync(owner, csrf);
        var unpaidWithLaterPay = await PurchaseAsync(owner, csrf, p3, s3, 5m, 10000m, 0m);
        using (var payRes = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf,
            $"/api/v1/suppliers/{s3}/payments",
            new { currencyCode = CurrencyCode.IQD, amount = 10000m, referenceNumber = "PAY-CHK", description = "later" },
            NewKey()))
        {
            Assert.Equal(HttpStatusCode.Created, payRes.StatusCode);
        }
        using (var res = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf,
            $"/api/v1/purchase-invoices/{unpaidWithLaterPay.Id}/void", null, NewKey()))
        {
            Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
        }

        // 4. Legacy purchase invoice (missing snapshots/checkpoint) -> 409 Conflict, state unchanged
        var (p4, s4) = await CreateProductAndSupplierAsync(owner, csrf);
        var legacyPur = await PurchaseAsync(owner, csrf, p4, s4, 5m, 10000m, 0m);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var row = await db.PurchaseInvoices.IgnoreQueryFilters().Include(x => x.Lines).SingleAsync(x => x.Id == legacyPur.Id);
            row.VoidPaymentCheckpoint = null;
            foreach (var l in row.Lines)
            {
                l.PreReceiptMwac = null;
                l.PreReceiptQuantity = null;
                l.ReceiptInventoryVersion = null;
            }
            await db.SaveChangesAsync();
        }
        using (var res = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf,
            $"/api/v1/purchase-invoices/{legacyPur.Id}/void", null, NewKey()))
        {
            Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
        }

        // 5. Post-receipt inventory mutation (even when quantity returns to original) -> 409 Conflict
        var (p5, s5) = await CreateProductAndSupplierAsync(owner, csrf);
        var mutatedPur = await PurchaseAsync(owner, csrf, p5, s5, 5m, 10000m, 0m);
        using (var adjIn = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/inventory/adjustments",
            new { productId = p5, warehouseId = factory.TenantAWh1Id, adjustmentType = "AdjustmentIn", quantity = 1m, reasonCode = "QA", notes = "in" }, NewKey()))
            Assert.Equal(HttpStatusCode.Created, adjIn.StatusCode);
        using (var adjOut = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/inventory/adjustments",
            new { productId = p5, warehouseId = factory.TenantAWh1Id, adjustmentType = "AdjustmentOut", quantity = 1m, reasonCode = "QA", notes = "out" }, NewKey()))
            Assert.Equal(HttpStatusCode.Created, adjOut.StatusCode);

        using (var res = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf,
            $"/api/v1/purchase-invoices/{mutatedPur.Id}/void", null, NewKey()))
        {
            Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
        }

        // Verify ALL 5 rejected voids left PurchaseStatus.Unallocated and zero PurchaseVoidOut movements
        using var verifyScope = factory.Services.CreateScope();
        var vdb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var ids = new[] { paidPur.Id, partialPur.Id, unpaidWithLaterPay.Id, legacyPur.Id, mutatedPur.Id };
        var statuses = await vdb.PurchaseInvoices.IgnoreQueryFilters()
            .Where(x => ids.Contains(x.Id)).Select(x => x.Status).ToListAsync();
        Assert.All(statuses, st => Assert.Equal(PurchaseStatus.Unallocated, st));
        Assert.False(await vdb.StockMovements.IgnoreQueryFilters()
            .AnyAsync(m => m.RelatedEntityId.HasValue && ids.Contains(m.RelatedEntityId.Value) && m.Type == MovementType.PurchaseVoidOut));
    }

    [Fact]
    public async Task ConfirmedSupplierCreditNote_PostsFaceValuePreservesSupplierCreditBalancesAndDistinguishesCostVariance()
    {
        var (client, csrf) = await factory.CreateAuthenticatedClientAsync(TradeCoreWebFactory.TenantAOwnerEmail);
        using var owner = client;

        // A. Unpaid purchase: missing or mismatched confirmed amount -> 400 with state unchanged
        var (pUnpaid, sUnpaid) = await CreateProductAndSupplierAsync(owner, csrf);
        var purUnpaid = await PurchaseAsync(owner, csrf, pUnpaid, sUnpaid, 4m, 10000m, 0m); // 40,000 total

        using (var missingRes = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf,
            $"/api/v1/purchase-invoices/{purUnpaid.Id}/return", null, NewKey()))
            Assert.Equal(HttpStatusCode.BadRequest, missingRes.StatusCode);

        using (var mismatchRes = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf,
            $"/api/v1/purchase-invoices/{purUnpaid.Id}/return",
            new { confirmedCreditNoteAmount = 39999m }, NewKey()))
            Assert.Equal(HttpStatusCode.BadRequest, mismatchRes.StatusCode);

        using (var okUnpaid = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf,
            $"/api/v1/purchase-invoices/{purUnpaid.Id}/return",
            new { confirmedCreditNoteAmount = 40000m }, NewKey()))
            Assert.Equal(HttpStatusCode.OK, okUnpaid.StatusCode);

        // B. Partially paid purchase (paid 20,000 of 50,000): face-value credit 50,000 -> supplier credit balance -20,000
        var (pPartial, sPartial) = await CreateProductAndSupplierAsync(owner, csrf);
        var purPartial = await PurchaseAsync(owner, csrf, pPartial, sPartial, 5m, 10000m, 20000m);
        using (var okPartial = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf,
            $"/api/v1/purchase-invoices/{purPartial.Id}/return",
            new { confirmedCreditNoteAmount = 50000m }, NewKey()))
            Assert.Equal(HttpStatusCode.OK, okPartial.StatusCode);

        // C. Fully paid purchase (paid 60,000 of 60,000) with different later MWAC & partial stock left:
        //    Face-value credit 60,000 posted independently of physical stock returned + CostVarianceAudit recorded!
        var (pPaid, sPaid) = await CreateProductAndSupplierAsync(owner, csrf);
        await PurchaseAsync(owner, csrf, pPaid, sPaid, 2m, 15000m, 30000m); // shifts MWAC
        var purPaid = await PurchaseAsync(owner, csrf, pPaid, sPaid, 6m, 10000m, 60000m); // 60,000 total; MWAC = (30k+60k)/8 = 11,250
        using (var adjOut = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/inventory/adjustments",
            new { productId = pPaid, warehouseId = factory.TenantAWh1Id, adjustmentType = "AdjustmentOut", quantity = 5m, reasonCode = "QA", notes = "partial" }, NewKey()))
            Assert.Equal(HttpStatusCode.Created, adjOut.StatusCode); // 3 units left in stock

        using (var okPaid = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf,
            $"/api/v1/purchase-invoices/{purPaid.Id}/return",
            new
            {
                confirmedCreditNoteAmount = 60000m,
                returnedLines = new[] { new { productId = pPaid, returnedQuantity = 3m } }
            }, NewKey()))
            Assert.Equal(HttpStatusCode.OK, okPaid.StatusCode);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var balUnpaid = await db.SupplierCurrencyBalances.IgnoreQueryFilters()
            .Where(b => b.SupplierId == sUnpaid && b.CurrencyCode == CurrencyCode.IQD).Select(b => b.Balance).SingleAsync();
        var balPartial = await db.SupplierCurrencyBalances.IgnoreQueryFilters()
            .Where(b => b.SupplierId == sPartial && b.CurrencyCode == CurrencyCode.IQD).Select(b => b.Balance).SingleAsync();
        var balPaid = await db.SupplierCurrencyBalances.IgnoreQueryFilters()
            .Where(b => b.SupplierId == sPaid && b.CurrencyCode == CurrencyCode.IQD).Select(b => b.Balance).SingleAsync();

        Assert.Equal(0m, balUnpaid);
        Assert.Equal(-20000m, balPartial); // Preserved supplier credit balance (no fictitious cash refund)
        Assert.Equal(-60000m, balPaid);    // Face-value credit note independent of only 3 units physically returned

        var varianceAudit = await db.CostVarianceAudits.IgnoreQueryFilters()
            .SingleAsync(v => v.PurchaseInvoiceId == purPaid.Id);
        Assert.Equal(3m, varianceAudit.ReturnedQuantity);
        Assert.Equal(10000m, varianceAudit.OriginalUnitCost);
        Assert.Equal(11250m, varianceAudit.CurrentAvgCost);
        Assert.Equal(-3750m, varianceAudit.VarianceAmount); // (10,000 - 11,250) * 3
    }

    [Fact]
    public async Task ConcurrentVoidAndUnallocatedSupplierPayment_AreAtomicAndNeverCorruptBalance()
    {
        var (client, csrf) = await factory.CreateAuthenticatedClientAsync(TradeCoreWebFactory.TenantAOwnerEmail);
        using var owner = client;
        var (peerClient, peerCsrf) = await factory.CreateAuthenticatedClientAsync(TradeCoreWebFactory.TenantAOwnerEmail);
        using var peer = peerClient;

        var (product, supplier) = await CreateProductAndSupplierAsync(owner, csrf);
        var purchase = await PurchaseAsync(owner, csrf, product, supplier, 5m, 10000m, 0m);

        await using var gate = new SqlConnection(factory.ConnectionString);
        await gate.OpenAsync();
        await using var tx = (SqlTransaction)await gate.BeginTransactionAsync();
        using var hold = new SqlCommand("""
            SELECT [Id] FROM [Suppliers] WITH (UPDLOCK, ROWLOCK)
            WHERE [TenantId] = @tenant AND [Id] = @supplier
            """, gate, tx);
        hold.Parameters.AddWithValue("@tenant", factory.TenantAId);
        hold.Parameters.AddWithValue("@supplier", supplier);
        Assert.Equal(supplier, await hold.ExecuteScalarAsync());

        var voidTask = TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf,
            $"/api/v1/purchase-invoices/{purchase.Id}/void", null, NewKey());
        var payTask = TradeCoreWebFactory.PostAuthorizedAsync(peer, peerCsrf,
            $"/api/v1/suppliers/{supplier}/payments",
            new { currencyCode = CurrencyCode.IQD, amount = 10000m, referenceNumber = "PAY-RACE", description = "race" },
            NewKey());

        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await using var probe = new SqlConnection(factory.ConnectionString);
            await probe.OpenAsync(timeout.Token);
            using var cmd = new SqlCommand("""
                WITH WaitChain AS (
                    SELECT session_id FROM sys.dm_exec_requests WHERE blocking_session_id = @gate
                    UNION ALL
                    SELECT request.session_id FROM sys.dm_exec_requests AS request
                    INNER JOIN WaitChain AS parent ON request.blocking_session_id = parent.session_id
                )
                SELECT COUNT(*) FROM WaitChain
                """, probe);
            cmd.Parameters.AddWithValue("@gate", gate.ServerProcessId);
            while ((int)(await cmd.ExecuteScalarAsync(timeout.Token))! < 2)
                await Task.Delay(20, timeout.Token);
        }
        finally
        {
            await tx.RollbackAsync();
        }

        using var voidRes = await voidTask;
        using var payRes = await payTask;

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var status = await db.PurchaseInvoices.IgnoreQueryFilters()
            .Where(x => x.Id == purchase.Id).Select(x => x.Status).SingleAsync();
        var balance = await db.SupplierCurrencyBalances.IgnoreQueryFilters()
            .Where(b => b.SupplierId == supplier && b.CurrencyCode == CurrencyCode.IQD).Select(b => b.Balance).SingleAsync();

        Assert.Equal(HttpStatusCode.Created, payRes.StatusCode);
        if (voidRes.StatusCode == HttpStatusCode.OK)
        {
            // Void ran first (balance 50k -> 0), then unallocated payment ran (0 -> -10k)
            Assert.Equal(PurchaseStatus.Voided, status);
            Assert.Equal(-10000m, balance);
        }
        else
        {
            // Payment ran first (balance 50k -> 40k, LastUnallocatedPaymentId updated), so void failed closed (409)
            Assert.Equal(HttpStatusCode.Conflict, voidRes.StatusCode);
            Assert.Equal(PurchaseStatus.Unallocated, status);
            Assert.Equal(40000m, balance);
        }
    }

    [Fact]
    public async Task AddPurchaseReversalProofMigration_UpgradesExistingPopulatedDatabaseCleanly()
    {
        var dbName = $"CodeVerseTrade_PurProof_{Guid.NewGuid():N}"[..36];
        var connStr = $"Server=(localdb)\\MSSQLLocalDB;Database={dbName};Trusted_Connection=True;TrustServerCertificate=True;";

        try
        {
            var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(connStr).Options;
            using var scope = factory.Services.CreateScope();
            var tenantContext = scope.ServiceProvider.GetRequiredService<ITenantContext>();
            await using (var db = new AppDbContext(options, tenantContext))
            {
                // 1. Create existing database at prior migration (20261208120000_AddStocktakeBookRowVersion)
                var migrator = db.GetService<IMigrator>();
                await migrator.MigrateAsync("20261208120000_AddStocktakeBookRowVersion");

                // 2. Seed a legacy purchase invoice & supplier balance under the old schema
                var tenantId = Guid.NewGuid();
                var whId = Guid.NewGuid();
                var supId = Guid.NewGuid();
                var prodId = Guid.NewGuid();
                var purId = Guid.NewGuid();
                var lineId = Guid.NewGuid();
                var now = DateTime.UtcNow;

                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO Tenants (Id, Name, IsActive, CreatedAtUtc) VALUES ({tenantId}, N'Legacy Tenant', 1, {now});
                    INSERT INTO Warehouses (Id, TenantId, Name, Location, IsActive, CreatedAtUtc) VALUES ({whId}, {tenantId}, N'Main', N'Baghdad', 1, {now});
                    INSERT INTO Suppliers (Id, TenantId, Name, Contact, IsActive, CreatedAtUtc) VALUES ({supId}, {tenantId}, N'Legacy Sup', N'0770', 1, {now});
                    INSERT INTO SupplierCurrencyBalances (Id, TenantId, SupplierId, CurrencyCode, Balance, UpdatedAtUtc)
                        VALUES ({Guid.NewGuid()}, {tenantId}, {supId}, {(int)CurrencyCode.IQD}, 50000, {now});
                    INSERT INTO Products (Id, TenantId, Sku, Name, Uom, IqdPrice, UsdPrice, ReorderLevel, IsArchived, CreatedAtUtc)
                        VALUES ({prodId}, {tenantId}, N'LEG-1', N'Legacy Prod', N'box', 15000, 10, 5, 0, {now});
                    INSERT INTO PurchaseInvoices (Id, TenantId, InvoiceNumber, SupplierId, WarehouseId, CurrencyCode, InvoiceExchangeRate, TotalAmount, PaidAmount, RemainingAmount, Status, IdempotencyKey, CreatedByUserId, CreatedAtUtc)
                        VALUES ({purId}, {tenantId}, N'PUR-LEG-1', {supId}, {whId}, {(int)CurrencyCode.IQD}, 1, 50000, 0, 50000, {(int)PurchaseStatus.Unallocated}, N'leg-k1', {Guid.NewGuid()}, {now});
                    INSERT INTO PurchaseInvoiceLines (Id, TenantId, PurchaseInvoiceId, ProductId, Quantity, UnitCost, UnitCostInCostCurrency, LineTotal)
                        VALUES ({lineId}, {tenantId}, {purId}, {prodId}, 5, 10000, 10000, 50000);
                    """);

                // 3. Upgrade existing populated DB to latest migration (idempotent MigrateAsync x2)
                await db.Database.MigrateAsync();
                await db.Database.MigrateAsync();
                Assert.Empty(await db.Database.GetPendingMigrationsAsync());

                // 4. Verify legacy rows preserved with NULL proof columns (so legacy void fails closed)
                var upgradedPur = await db.PurchaseInvoices.IgnoreQueryFilters().Include(x => x.Lines).SingleAsync(x => x.Id == purId);
                Assert.Null(upgradedPur.VoidPaymentCheckpoint);
                var upgradedLine = Assert.Single(upgradedPur.Lines);
                Assert.Equal(5m, upgradedLine.Quantity);
                Assert.Null(upgradedLine.PreReceiptQuantity);
                Assert.Null(upgradedLine.PreReceiptMwac);
                Assert.Null(upgradedLine.ReceiptInventoryVersion);
            }

            await using var sql = new SqlConnection(connStr);
            await sql.OpenAsync();

            using var migCmd = new SqlCommand(
                "SELECT COUNT(*) FROM [__EFMigrationsHistory] WHERE [MigrationId] = '20261208210000_AddPurchaseReversalProof'",
                sql);
            Assert.Equal(1, (int)(await migCmd.ExecuteScalarAsync())!);

            using var colCmd = new SqlCommand("""
                SELECT COUNT(*) FROM INFORMATION_SCHEMA.COLUMNS
                WHERE (TABLE_NAME = 'PurchaseInvoices' AND COLUMN_NAME = 'VoidPaymentCheckpoint')
                   OR (TABLE_NAME = 'SupplierCurrencyBalances' AND COLUMN_NAME = 'LastUnallocatedPaymentId')
                   OR (TABLE_NAME = 'PurchaseInvoiceLines' AND COLUMN_NAME IN ('PreReceiptQuantity', 'PreReceiptMwac', 'ReceiptInventoryVersion'))
                """, sql);
            Assert.Equal(5, (int)(await colCmd.ExecuteScalarAsync())!);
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

    [Fact]
    public async Task SalesReturn_CreditsFullTotalAmountForPaidPartiallyPaidAndSubsequentReceipt_AndBlocksArchivedCustomer()
    {
        var (client, csrf) = await factory.CreateAuthenticatedClientAsync(TradeCoreWebFactory.TenantAOwnerEmail);
        using var owner = client;
        var (product, supplier) = await CreateProductAndSupplierAsync(owner, csrf);
        await PurchaseAsync(owner, csrf, product, supplier, 30m, 10000m, 0m);

        async Task<Guid> CreateCustomerAsync(string tag)
        {
            using var res = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/customers",
                new { name = $"RetCust-{tag}-{NewKey()[..6]}", city = "Najaf", iqdCreditLimit = 500000m, usdCreditLimit = 1000m });
            Assert.Equal(HttpStatusCode.Created, res.StatusCode);
            return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        }

        async Task<(Guid Id, decimal Total)> SellAsync(Guid custId, decimal qty, decimal paid)
        {
            using var res = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/sales-invoices", new
            {
                customerId = custId,
                warehouseId = factory.TenantAWh1Id,
                currencyCode = CurrencyCode.IQD,
                paidAmount = paid,
                creditOverrideRequested = false,
                invoiceExchangeRate = 1m,
                lines = new[] { new { productId = product, quantity = qty } }
            }, NewKey());
            Assert.Equal(HttpStatusCode.Created, res.StatusCode);
            var json = await res.Content.ReadFromJsonAsync<JsonElement>();
            return (json.GetProperty("id").GetGuid(), json.GetProperty("totalAmount").GetDecimal());
        }

        // 1. Fully paid sale (5 * 20,000 = 100,000, paid 100,000) -> return leaves -100,000 customer credit balance
        var cPaid = await CreateCustomerAsync("Paid");
        var (salePaidId, totalPaid) = await SellAsync(cPaid, 5m, 100000m);
        Assert.Equal(100000m, totalPaid);
        using (var ret = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, $"/api/v1/sales-invoices/{salePaidId}/return", null, NewKey()))
            Assert.Equal(HttpStatusCode.OK, ret.StatusCode);

        // 2. Partially paid sale (5 * 20,000 = 100,000, paid 40,000) -> return leaves -40,000 customer credit balance
        var cPartial = await CreateCustomerAsync("Partial");
        var (salePartialId, _) = await SellAsync(cPartial, 5m, 40000m);
        using (var ret = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, $"/api/v1/sales-invoices/{salePartialId}/return", null, NewKey()))
            Assert.Equal(HttpStatusCode.OK, ret.StatusCode);

        // 3. Unpaid sale (100,000) + subsequent unallocated receipt (60,000) -> return leaves -60,000 customer credit balance
        var cReceipt = await CreateCustomerAsync("Receipt");
        var (saleRcptId, _) = await SellAsync(cReceipt, 5m, 0m);
        using (var rcpt = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, $"/api/v1/customers/{cReceipt}/receipts",
            new { currencyCode = CurrencyCode.IQD, amount = 60000m, referenceNumber = "RCP-RET", description = "later" }, NewKey()))
            Assert.Equal(HttpStatusCode.Created, rcpt.StatusCode);
        using (var ret = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, $"/api/v1/sales-invoices/{saleRcptId}/return", null, NewKey()))
            Assert.Equal(HttpStatusCode.OK, ret.StatusCode);

        // 4. Paid sale on archived customer (balance 0 allows archive) -> return must fail closed 409 (no credit on archived customer)
        var cArch = await CreateCustomerAsync("Archived");
        var (saleArchId, _) = await SellAsync(cArch, 2m, 40000m);
        using (var del = new HttpRequestMessage(HttpMethod.Delete, $"/api/v1/customers/{cArch}"))
        {
            del.Headers.Add("X-CSRF-TOKEN", csrf);
            using var delRes = await owner.SendAsync(del);
            Assert.Equal(HttpStatusCode.NoContent, delRes.StatusCode);
        }
        using (var retArch = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, $"/api/v1/sales-invoices/{saleArchId}/return", null, NewKey()))
            Assert.Equal(HttpStatusCode.Conflict, retArch.StatusCode);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(-100000m, await db.CustomerCurrencyBalances.IgnoreQueryFilters()
            .Where(b => b.CustomerId == cPaid && b.CurrencyCode == CurrencyCode.IQD).Select(b => b.Balance).SingleAsync());
        Assert.Equal(-40000m, await db.CustomerCurrencyBalances.IgnoreQueryFilters()
            .Where(b => b.CustomerId == cPartial && b.CurrencyCode == CurrencyCode.IQD).Select(b => b.Balance).SingleAsync());
        Assert.Equal(-60000m, await db.CustomerCurrencyBalances.IgnoreQueryFilters()
            .Where(b => b.CustomerId == cReceipt && b.CurrencyCode == CurrencyCode.IQD).Select(b => b.Balance).SingleAsync());
        Assert.Equal(0m, await db.CustomerCurrencyBalances.IgnoreQueryFilters()
            .Where(b => b.CustomerId == cArch && b.CurrencyCode == CurrencyCode.IQD).Select(b => b.Balance).SingleAsync());
        Assert.False(await db.SalesInvoices.IgnoreQueryFilters()
            .Where(i => i.Id == saleArchId).Select(i => i.IsReturned).SingleAsync());

        // Paid return wrote a real CustomerLedgerEntry with Credit = 100,000
        var paidEntry = await db.CustomerLedgerEntries.IgnoreQueryFilters()
            .Where(e => e.CustomerId == cPaid && e.ReferenceNumber.StartsWith("RET-")).SingleAsync();
        Assert.Equal(100000m, paidEntry.Credit);
        Assert.Equal(-100000m, paidEntry.RunningBalance);
    }

    [Fact]
    public async Task PurchaseCreditNote_SeparatesConfirmedPhysicalReturnFromCreditAmount_NeverInfersUnconfirmedStock()
    {
        var (client, csrf) = await factory.CreateAuthenticatedClientAsync(TradeCoreWebFactory.TenantAOwnerEmail);
        using var owner = client;

        // Case 1: Pure commercial credit note (returnedLines omitted / empty) -> ZERO stock deducted even when stock exists
        var (p1, s1) = await CreateProductAndSupplierAsync(owner, csrf);
        await PurchaseAsync(owner, csrf, p1, s1, 10m, 10000m, 0m);
        var pur1 = await PurchaseAsync(owner, csrf, p1, s1, 5m, 10000m, 0m); // total stock = 15

        using (var cn1 = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf,
            $"/api/v1/purchase-invoices/{pur1.Id}/return",
            new { confirmedCreditNoteAmount = 50000m, returnedLines = Array.Empty<object>() }, NewKey()))
            Assert.Equal(HttpStatusCode.OK, cn1.StatusCode);

        // Case 2: Explicit partial physical return (2 of 5) -> deducts strictly 2 (never 5), rejects invalid / over-stock first
        var (p2, s2) = await CreateProductAndSupplierAsync(owner, csrf);
        await PurchaseAsync(owner, csrf, p2, s2, 10m, 12000m, 0m);
        var pur2 = await PurchaseAsync(owner, csrf, p2, s2, 5m, 10000m, 50000m); // stock = 15, paid in full

        // Reject returnedQuantity > purchasedQuantity (400)
        using (var overPur = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf,
            $"/api/v1/purchase-invoices/{pur2.Id}/return",
            new { confirmedCreditNoteAmount = 50000m, returnedLines = new[] { new { productId = p2, returnedQuantity = 6m } } }, NewKey()))
            Assert.Equal(HttpStatusCode.BadRequest, overPur.StatusCode);

        // Reject unknown product (400)
        using (var badProd = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf,
            $"/api/v1/purchase-invoices/{pur2.Id}/return",
            new { confirmedCreditNoteAmount = 50000m, returnedLines = new[] { new { productId = Guid.NewGuid(), returnedQuantity = 1m } } }, NewKey()))
            Assert.Equal(HttpStatusCode.BadRequest, badProd.StatusCode);

        // Reject duplicate product lines (400)
        using (var dupProd = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf,
            $"/api/v1/purchase-invoices/{pur2.Id}/return",
            new { confirmedCreditNoteAmount = 50000m, returnedLines = new[] { new { productId = p2, returnedQuantity = 1m }, new { productId = p2, returnedQuantity = 1m } } }, NewKey()))
            Assert.Equal(HttpStatusCode.BadRequest, dupProd.StatusCode);

        // Explicit 2-unit physical return succeeds
        using (var cn2 = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf,
            $"/api/v1/purchase-invoices/{pur2.Id}/return",
            new { confirmedCreditNoteAmount = 50000m, returnedLines = new[] { new { productId = p2, returnedQuantity = 2m } } }, NewKey()))
            Assert.Equal(HttpStatusCode.OK, cn2.StatusCode);

        // Case 3: Confirmed physical return exceeds current warehouse stock -> fails closed 409 (never clamps via Math.Min)
        var (p3, s3) = await CreateProductAndSupplierAsync(owner, csrf);
        var pur3 = await PurchaseAsync(owner, csrf, p3, s3, 5m, 10000m, 0m);
        using (var adj = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/inventory/adjustments",
            new { productId = p3, warehouseId = factory.TenantAWh1Id, adjustmentType = "AdjustmentOut", quantity = 4m, reasonCode = "QA", notes = "leave 1" }, NewKey()))
            Assert.Equal(HttpStatusCode.Created, adj.StatusCode); // stock = 1

        using (var overStock = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf,
            $"/api/v1/purchase-invoices/{pur3.Id}/return",
            new { confirmedCreditNoteAmount = 50000m, returnedLines = new[] { new { productId = p3, returnedQuantity = 3m } } }, NewKey()))
            Assert.Equal(HttpStatusCode.Conflict, overStock.StatusCode);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        // Case 1 assertions: stock still 15, zero PurchaseReturnOut & zero CostVarianceAudit
        Assert.Equal(15m, await db.StockBalances.IgnoreQueryFilters()
            .Where(b => b.ProductId == p1 && b.WarehouseId == factory.TenantAWh1Id).Select(b => b.Quantity).SingleAsync());
        Assert.False(await db.StockMovements.IgnoreQueryFilters()
            .AnyAsync(m => m.RelatedEntityId == pur1.Id && m.Type == MovementType.PurchaseReturnOut));
        Assert.False(await db.CostVarianceAudits.IgnoreQueryFilters()
            .AnyAsync(v => v.PurchaseInvoiceId == pur1.Id));

        // Case 2 assertions: stock = 15 - 2 = 13, PurchaseReturnOut qty = 2, CostVarianceAudit qty = 2
        Assert.Equal(13m, await db.StockBalances.IgnoreQueryFilters()
            .Where(b => b.ProductId == p2 && b.WarehouseId == factory.TenantAWh1Id).Select(b => b.Quantity).SingleAsync());
        Assert.Equal(2m, await db.StockMovements.IgnoreQueryFilters()
            .Where(m => m.RelatedEntityId == pur2.Id && m.Type == MovementType.PurchaseReturnOut).Select(m => m.Quantity).SingleAsync());
        Assert.Equal(2m, await db.CostVarianceAudits.IgnoreQueryFilters()
            .Where(v => v.PurchaseInvoiceId == pur2.Id).Select(v => v.ReturnedQuantity).SingleAsync());

        // Case 3 assertions: rejected 409 left stock = 1 and purchase Unallocated
        Assert.Equal(1m, await db.StockBalances.IgnoreQueryFilters()
            .Where(b => b.ProductId == p3 && b.WarehouseId == factory.TenantAWh1Id).Select(b => b.Quantity).SingleAsync());
        Assert.Equal(PurchaseStatus.Unallocated, await db.PurchaseInvoices.IgnoreQueryFilters()
            .Where(p => p.Id == pur3.Id).Select(p => p.Status).SingleAsync());
    }

    private async Task<(Guid Product, Guid Supplier)> CreateProductAndSupplierAsync(HttpClient client, string csrf)
    {
        var suffix = NewKey()[..10];
        using var prodRes = await TradeCoreWebFactory.PostAuthorizedAsync(client, csrf, "/api/v1/products",
            new CreateProductCommand($"PRV-{suffix}", null, $"Reversal Prod {suffix}", "box", 20000m, 15m, 0m, CurrencyCode.IQD));
        Assert.Equal(HttpStatusCode.Created, prodRes.StatusCode);
        var prod = (await prodRes.Content.ReadFromJsonAsync<ProductDto>(TradeCoreWebFactory.JsonOptions))!;

        using var supRes = await TradeCoreWebFactory.PostAuthorizedAsync(client, csrf, "/api/v1/suppliers",
            new { name = $"Reversal Sup {suffix}", contact = "Baghdad" });
        Assert.Equal(HttpStatusCode.Created, supRes.StatusCode);
        var supId = (await supRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        return (prod.Id, supId);
    }

    private async Task<PurchaseInvoiceDto> PurchaseAsync(
        HttpClient client, string csrf, Guid product, Guid supplier, decimal qty, decimal unitCost, decimal paid)
    {
        using var res = await TradeCoreWebFactory.PostAuthorizedAsync(client, csrf, "/api/v1/purchase-invoices",
            new
            {
                supplierId = supplier,
                warehouseId = factory.TenantAWh1Id,
                currencyCode = CurrencyCode.IQD,
                invoiceExchangeRate = 1m,
                paidAmount = paid,
                lines = new[] { new { productId = product, quantity = qty, unitCost } }
            }, NewKey());
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return (await res.Content.ReadFromJsonAsync<PurchaseInvoiceDto>(TradeCoreWebFactory.JsonOptions))!;
    }

    private static string NewKey() => Guid.NewGuid().ToString("N");
}
