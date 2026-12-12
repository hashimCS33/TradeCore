using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CodeVerseTrade.Application.Features.Customers;
using CodeVerseTrade.Application.Features.Inventory.Stocktake;
using CodeVerseTrade.Application.Features.Inventory.TransferStock;
using CodeVerseTrade.Application.Features.Products.CreateProduct;
using CodeVerseTrade.Application.Features.Purchases.CreatePurchaseInvoice;
using CodeVerseTrade.Application.Features.Reports;
using CodeVerseTrade.Application.Features.Sales;
using CodeVerseTrade.Application.Features.Sales.CreateSalesInvoice;
using CodeVerseTrade.Domain.Enums;
using CodeVerseTrade.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CodeVerseTrade.IntegrationTests;

public sealed class FinancialTransactionsAndInvariantsTests(TradeCoreWebFactory factory)
    : IClassFixture<TradeCoreWebFactory>
{
    [Fact]
    public async Task FullLifecycle_PurchaseMwac_SaleReturn_PurchaseVoidVsReturn_Transfer_Stocktake_Reports_AndSqlReconciliation()
    {
        var (owner, csrf) = await factory.CreateAuthenticatedClientAsync(TradeCoreWebFactory.TenantAOwnerEmail);

        // 1. Create Product P1 (IQD) and Supplier S1 and Customer C1
        var p1Resp = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/products",
            new CreateProductCommand($"FIN-{Guid.NewGuid():N}"[..10], $"6289{Guid.NewGuid():N}"[..13], "رز بسمتي 5كغم", "كيس", 15000m, 11m, 5m, CurrencyCode.IQD));
        Assert.Equal(HttpStatusCode.Created, p1Resp.StatusCode);
        var p1 = (await p1Resp.Content.ReadFromJsonAsync<ProductDto>(TradeCoreWebFactory.JsonOptions))!;

        var supResp = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/suppliers",
            new { name = "مورد المواد الغذائية", contact = "07711112222" });
        Assert.Equal(HttpStatusCode.Created, supResp.StatusCode);
        var supId = (await supResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var custResp = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/customers",
            new CreateCustomerCommand("أسواق المنصور", "بغداد", 5000000m, 5000m));
        Assert.Equal(HttpStatusCode.Created, custResp.StatusCode);
        var cust = (await custResp.Content.ReadFromJsonAsync<CustomerDto>(TradeCoreWebFactory.JsonOptions))!;

        // 2. Purchase #1: 10 units @ 10,000 IQD into Wh1 => MWAC = 10,000
        var pur1Resp = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/purchase-invoices",
            new
            {
                supplierId = supId,
                warehouseId = factory.TenantAWh1Id,
                currencyCode = CurrencyCode.IQD,
                invoiceExchangeRate = 1m,
                paidAmount = 20000m,
                lines = new[] { new { productId = p1.Id, quantity = 10m, unitCost = 10000m } }
            },
            $"fin-pur1-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.Created, pur1Resp.StatusCode);
        var pur1 = (await pur1Resp.Content.ReadFromJsonAsync<PurchaseInvoiceDto>(TradeCoreWebFactory.JsonOptions))!;
        Assert.Equal(100000m, pur1.TotalAmount);
        Assert.Equal(80000m, pur1.RemainingAmount);

        // 3. Purchase #2 (pre-sale void candidate): 10 units @ 12,000 IQD into Wh1 => MWAC becomes 11,000
        var pur2Resp = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/purchase-invoices",
            new
            {
                supplierId = supId,
                warehouseId = factory.TenantAWh1Id,
                currencyCode = CurrencyCode.IQD,
                invoiceExchangeRate = 1m,
                paidAmount = 0m,
                lines = new[] { new { productId = p1.Id, quantity = 10m, unitCost = 12000m } }
            },
            $"fin-pur2-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.Created, pur2Resp.StatusCode);
        var pur2 = (await pur2Resp.Content.ReadFromJsonAsync<PurchaseInvoiceDto>(TradeCoreWebFactory.JsonOptions))!;

        // Void Purchase #2 BEFORE any sale => exact MWAC reversal back to 10,000
        var voidPur2Resp = await TradeCoreWebFactory.PostAuthorizedAsync(
            owner, csrf, $"/api/v1/purchase-invoices/{pur2.Id}/void", null, $"fin-void2-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.OK, voidPur2Resp.StatusCode);

        // 4. Purchase #3: 10 units @ 12,000 IQD => MWAC = 11,000 again (will be post-sale)
        var pur3Resp = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/purchase-invoices",
            new
            {
                supplierId = supId,
                warehouseId = factory.TenantAWh1Id,
                currencyCode = CurrencyCode.IQD,
                invoiceExchangeRate = 1m,
                paidAmount = 0m,
                lines = new[] { new { productId = p1.Id, quantity = 10m, unitCost = 12000m } }
            },
            $"fin-pur3-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.Created, pur3Resp.StatusCode);
        var pur3 = (await pur3Resp.Content.ReadFromJsonAsync<PurchaseInvoiceDto>(TradeCoreWebFactory.JsonOptions))!;

        // 5. Sales Invoice #1: Sell 4 units @ 15,000 IQD = 60,000 IQD (paid 10,000, credit 50,000)
        var sale1Resp = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/sales-invoices",
            new
            {
                customerId = cust.Id,
                warehouseId = factory.TenantAWh1Id,
                currencyCode = CurrencyCode.IQD,
                paidAmount = 10000m,
                creditOverrideRequested = false,
                lines = new[] { new SalesLineRequest(p1.Id, 4m) }
            },
            $"fin-sale1-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.Created, sale1Resp.StatusCode);
        var sale1 = (await sale1Resp.Content.ReadFromJsonAsync<SalesInvoiceDto>(TradeCoreWebFactory.JsonOptions))!;
        Assert.Equal(60000m, sale1.TotalAmount);
        Assert.Equal(50000m, sale1.RemainingAmount);
        Assert.Equal(44000m, sale1.TotalCostAtSale); // 4 * 11,000 MWAC

        // Print view check (BUG-004)
        var printResp = await owner.GetAsync($"/api/v1/sales-invoices/{sale1.Id}/print");
        Assert.Equal(HttpStatusCode.OK, printResp.StatusCode);
        var printDto = (await printResp.Content.ReadFromJsonAsync<SalesInvoicePrintDto>(TradeCoreWebFactory.JsonOptions))!;
        Assert.Equal(sale1.InvoiceNumber, printDto.InvoiceNumber);
        Assert.Single(printDto.Lines);

        // 6. Attempt Void on Purchase #3 AFTER sale => 409 Conflict
        var voidPur3Resp = await TradeCoreWebFactory.PostAuthorizedAsync(
            owner, csrf, $"/api/v1/purchase-invoices/{pur3.Id}/void", null, $"fin-void3-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.Conflict, voidPur3Resp.StatusCode);

        // Post-sale Purchase Return on Purchase #3 => 200 OK + CostVarianceAudit created for confirmed returned units
        var retPur3Resp = await TradeCoreWebFactory.PostAuthorizedAsync(
            owner, csrf, $"/api/v1/purchase-invoices/{pur3.Id}/return",
            new
            {
                confirmedCreditNoteAmount = pur3.TotalAmount,
                returnedLines = new[] { new { productId = p1.Id, returnedQuantity = 10m } }
            },
            $"fin-ret3-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.OK, retPur3Resp.StatusCode);

        // 7. Customer Receipt: 20,000 IQD (reduces customer IQD balance from 50,000 to 30,000)
        var rcptResp = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, $"/api/v1/customers/{cust.Id}/receipts",
            new { currencyCode = CurrencyCode.IQD, amount = 20000m, referenceNumber = "RCP-001", description = "دفعة نقدية" },
            $"fin-rcpt-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.Created, rcptResp.StatusCode);

        // 8. Supplier Payment: 30,000 IQD
        var payResp = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, $"/api/v1/suppliers/{supId}/payments",
            new { currencyCode = CurrencyCode.IQD, amount = 30000m, referenceNumber = "PAY-001", description = "دفعة للمورد" },
            $"fin-pay-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.Created, payResp.StatusCode);

        // 9. Sales Return on Sale #1 => restores 4 units to Wh1 and credits customer balance
        var saleRetResp = await TradeCoreWebFactory.PostAuthorizedAsync(
            owner, csrf, $"/api/v1/sales-invoices/{sale1.Id}/return", null, $"fin-saleret-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.OK, saleRetResp.StatusCode);

        // 10. Inter-warehouse Transfer: 3 units Wh1 -> Wh2 (shared TransferId + CreatedAtUtc)
        var trfResp = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/inventory/transfers",
            new { productId = p1.Id, fromWarehouseId = factory.TenantAWh1Id, toWarehouseId = factory.TenantAWh2Id, quantity = 3m },
            $"fin-trf-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.Created, trfResp.StatusCode);
        var trf = (await trfResp.Content.ReadFromJsonAsync<TransferResultDto>(TradeCoreWebFactory.JsonOptions))!;

        // 11. Stocktake (US-14): count Wh2 as 5 (variance +2) -> approve -> re-approve returns 409
        var stSubmit = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/inventory/stocktakes",
            new SubmitStocktakeCommand(factory.TenantAWh2Id, [new StocktakeCountItem(p1.Id, 5m)]));
        Assert.Equal(HttpStatusCode.Created, stSubmit.StatusCode);
        var st = (await stSubmit.Content.ReadFromJsonAsync<StocktakeSessionDto>(TradeCoreWebFactory.JsonOptions))!;

        var stApprove = await TradeCoreWebFactory.PostAuthorizedAsync(
            owner, csrf, $"/api/v1/inventory/stocktakes/{st.Id}/approve", null, $"fin-st1-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.OK, stApprove.StatusCode);

        var stReapprove = await TradeCoreWebFactory.PostAuthorizedAsync(
            owner, csrf, $"/api/v1/inventory/stocktakes/{st.Id}/approve", null, $"fin-st2-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.Conflict, stReapprove.StatusCode);

        // 12. Operational Reports (US-15): 4 reports with separate IQD/USD totals
        var repResp = await owner.GetAsync("/api/v1/reports/operational");
        Assert.Equal(HttpStatusCode.OK, repResp.StatusCode);
        var rep = (await repResp.Content.ReadFromJsonAsync<OperationalReportsDto>(TradeCoreWebFactory.JsonOptions))!;
        Assert.NotEmpty(rep.WarehouseValuations);
        Assert.Equal(CurrencyCode.IQD, rep.SalesProfitIqd.CurrencyCode);
        Assert.Equal(CurrencyCode.USD, rep.SalesProfitUsd.CurrencyCode);

        // 13. DIRECT SQL SERVER LEDGER RECONCILIATION INVARIANTS (Rule 14)
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var tenantId = factory.TenantAId;

        // 13a. Verify CostVarianceAudit row exists for Post-Sale Purchase Return
        var varianceExists = await db.CostVarianceAudits
            .IgnoreQueryFilters()
            .AnyAsync(v => v.TenantId == tenantId && v.PurchaseInvoiceId == pur3.Id);
        Assert.True(varianceExists);

        // 13b. Verify paired TransferOut + TransferIn share TransferId and exact CreatedAtUtc
        var trfMoves = await db.StockMovements
            .IgnoreQueryFilters()
            .Where(m => m.TenantId == tenantId && m.TransferId == trf.TransferId)
            .ToListAsync();
        Assert.Equal(2, trfMoves.Count);
        Assert.Equal(trfMoves[0].CreatedAtUtc, trfMoves[1].CreatedAtUtc);

        // 13c. StockBalance == SUM(In) - SUM(Out) for every (ProductId, WarehouseId) in Tenant A
        var stockBalances = await db.StockBalances.IgnoreQueryFilters().Where(b => b.TenantId == tenantId).ToListAsync();
        var stockMovements = await db.StockMovements.IgnoreQueryFilters().Where(m => m.TenantId == tenantId).ToListAsync();

        foreach (var bal in stockBalances)
        {
            var moves = stockMovements.Where(m => m.ProductId == bal.ProductId && m.WarehouseId == bal.WarehouseId);
            var sumIn = moves.Where(m => m.Type is MovementType.PurchaseIn or MovementType.TransferIn or MovementType.SalesReturnIn or MovementType.AdjustmentIn).Sum(m => m.Quantity);
            var sumOut = moves.Where(m => m.Type is MovementType.SaleOut or MovementType.TransferOut or MovementType.PurchaseVoidOut or MovementType.PurchaseReturnOut or MovementType.AdjustmentOut).Sum(m => m.Quantity);
            Assert.Equal(sumIn - sumOut, bal.Quantity);
            Assert.True(bal.Quantity >= 0m);
        }

        // 13d. CustomerCurrencyBalance == SUM(Debit) - SUM(Credit) for every (CustomerId, CurrencyCode)
        var custBalances = await db.CustomerCurrencyBalances.IgnoreQueryFilters().Where(b => b.TenantId == tenantId).ToListAsync();
        var custEntries = await db.CustomerLedgerEntries.IgnoreQueryFilters().Where(e => e.TenantId == tenantId).ToListAsync();
        foreach (var cb in custBalances)
        {
            var ledgerSum = custEntries
                .Where(e => e.CustomerId == cb.CustomerId && e.CurrencyCode == cb.CurrencyCode)
                .Sum(e => e.Debit - e.Credit);
            Assert.Equal(ledgerSum, cb.Balance);
        }

        // 13e. SupplierCurrencyBalance == SUM(Credit) - SUM(Debit) for every (SupplierId, CurrencyCode)
        var supBalances = await db.SupplierCurrencyBalances.IgnoreQueryFilters().Where(b => b.TenantId == tenantId).ToListAsync();
        var supEntries = await db.SupplierLedgerEntries.IgnoreQueryFilters().Where(e => e.TenantId == tenantId).ToListAsync();
        foreach (var sb in supBalances)
        {
            var ledgerSum = supEntries
                .Where(e => e.SupplierId == sb.SupplierId && e.CurrencyCode == sb.CurrencyCode)
                .Sum(e => e.Credit - e.Debit);
            Assert.Equal(ledgerSum, sb.Balance);
        }
    }
}
