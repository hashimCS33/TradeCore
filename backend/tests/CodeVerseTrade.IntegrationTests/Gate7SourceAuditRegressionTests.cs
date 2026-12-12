using System.Net;
using System.Net.Http.Json;
using CodeVerseTrade.Application.Features.Customers;
using CodeVerseTrade.Application.Features.Inventory;
using CodeVerseTrade.Application.Features.Inventory.AdjustStock;
using CodeVerseTrade.Application.Features.Products;
using CodeVerseTrade.Application.Features.Products.CreateProduct;
using CodeVerseTrade.Application.Features.Sales.CreateSalesInvoice;
using CodeVerseTrade.Application.Features.Suppliers;
using CodeVerseTrade.Domain.Enums;
using CodeVerseTrade.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CodeVerseTrade.IntegrationTests;

public sealed class Gate7SourceAuditRegressionTests(TradeCoreWebFactory factory)
    : IClassFixture<TradeCoreWebFactory>
{
    private static async Task<HttpResponseMessage> SendAuthorizedAsync(
        HttpClient client,
        HttpMethod method,
        string csrfToken,
        string url,
        object? body = null,
        string? idempotencyKey = null)
    {
        using var req = new HttpRequestMessage(method, url);
        req.Headers.Add("X-CSRF-TOKEN", csrfToken);
        if (!string.IsNullOrWhiteSpace(idempotencyKey))
            req.Headers.Add("Idempotency-Key", idempotencyKey);
        if (body is not null)
            req.Content = JsonContent.Create(body, options: TradeCoreWebFactory.JsonOptions);
        return await client.SendAsync(req);
    }

    [Fact]
    public async Task CrossCurrencyPurchase_IqdIntoUsdCost_DividesByRate_AndRejectsInvalidRates()
    {
        var (owner, csrf) = await factory.CreateAuthenticatedClientAsync(TradeCoreWebFactory.TenantAOwnerEmail);

        // Product cost currency is USD
        var prodRes = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/products", new
        {
            sku = $"CC-PUR-{Guid.NewGuid():N}"[..16],
            barcode = (string?)null,
            name = "USD Cost Product",
            uom = "Carton",
            iqdPrice = 30000m,
            usdPrice = 20.00m,
            initialUnitCost = 0m,
            costCurrencyCode = CurrencyCode.USD,
            reorderLevel = 5m
        });
        Assert.Equal(HttpStatusCode.Created, prodRes.StatusCode);
        var prod = (await prodRes.Content.ReadFromJsonAsync<ProductDto>(TradeCoreWebFactory.JsonOptions))!;

        var supRes = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/suppliers", new
        {
            name = "Cross-Currency Supplier",
            contact = "Baghdad"
        });
        Assert.Equal(HttpStatusCode.Created, supRes.StatusCode);
        var sup = (await supRes.Content.ReadFromJsonAsync<SupplierDto>(TradeCoreWebFactory.JsonOptions))!;

        // 1) Reject rate == 1 on cross-currency purchase
        var badRate1 = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/purchase-invoices", new
        {
            supplierId = sup.Id,
            warehouseId = factory.TenantAWh1Id,
            currencyCode = CurrencyCode.IQD,
            invoiceExchangeRate = 1m,
            paidAmount = 0m,
            lines = new[] { new { productId = prod.Id, quantity = 10m, unitCost = 15000m } }
        }, $"cc-pur-bad1-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.BadRequest, badRate1.StatusCode);

        // 2) Reject 5-decimal rate (> SQL decimal(18,4))
        var badScale = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/purchase-invoices", new
        {
            supplierId = sup.Id,
            warehouseId = factory.TenantAWh1Id,
            currencyCode = CurrencyCode.IQD,
            invoiceExchangeRate = 1500.12345m,
            paidAmount = 0m,
            lines = new[] { new { productId = prod.Id, quantity = 10m, unitCost = 15000m } }
        }, $"cc-pur-scale-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.BadRequest, badScale.StatusCode);

        // 3) Valid IQD purchase @ 1500 rate: 15,000 IQD / 1500 = 10.0000 USD cost (NOT 22,500,000!)
        var okPur = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/purchase-invoices", new
        {
            supplierId = sup.Id,
            warehouseId = factory.TenantAWh1Id,
            currencyCode = CurrencyCode.IQD,
            invoiceExchangeRate = 1500m,
            paidAmount = 0m,
            lines = new[] { new { productId = prod.Id, quantity = 10m, unitCost = 15000m } }
        }, $"cc-pur-ok-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.Created, okPur.StatusCode);

        var catalog = (await owner.GetFromJsonAsync<List<ProductCatalogItemDto>>("/api/v1/products", TradeCoreWebFactory.JsonOptions))!;
        var updatedProd = catalog.Single(p => p.Id == prod.Id);
        Assert.Equal(10.0000m, updatedProd.AverageUnitCost);

        // 4) Cross-currency sale also rejects 5-decimal rate (400)
        var custRes = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/customers", new
        {
            name = "CC Sale Customer",
            city = "Baghdad",
            iqdCreditLimit = 1000000m,
            usdCreditLimit = 1000m
        });
        var cust = (await custRes.Content.ReadFromJsonAsync<CustomerDto>(TradeCoreWebFactory.JsonOptions))!;

        var badSaleScale = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/sales-invoices", new
        {
            customerId = cust.Id,
            warehouseId = factory.TenantAWh1Id,
            currencyCode = CurrencyCode.IQD,
            paidAmount = 0m,
            creditOverrideRequested = false,
            invoiceExchangeRate = 1480.12345m,
            lines = new[] { new { productId = prod.Id, quantity = 1m } }
        }, $"cc-sale-scale-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.BadRequest, badSaleScale.StatusCode);
    }

    [Fact]
    public async Task ProductCrud_EnforcesRowVersionConflict_AndSoftArchivePreservesHistory()
    {
        var (owner, csrf) = await factory.CreateAuthenticatedClientAsync(TradeCoreWebFactory.TenantAOwnerEmail);

        var prodRes = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/products", new
        {
            sku = $"CRUD-P-{Guid.NewGuid():N}"[..16],
            barcode = $"6287{Random.Shared.Next(100000, 999999)}",
            name = "Original Product",
            uom = "Carton",
            iqdPrice = 10000m,
            usdPrice = 7.00m,
            initialUnitCost = 6000m,
            costCurrencyCode = CurrencyCode.IQD,
            reorderLevel = 5m
        });
        Assert.Equal(HttpStatusCode.Created, prodRes.StatusCode);
        var prod = (await prodRes.Content.ReadFromJsonAsync<ProductDto>(TradeCoreWebFactory.JsonOptions))!;
        Assert.False(string.IsNullOrWhiteSpace(prod.RowVersion));

        // Seed stock + post a real sales invoice so historical FK references exist
        var adjRes = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/inventory/adjustments", new
        {
            productId = prod.Id,
            warehouseId = factory.TenantAWh1Id,
            adjustmentType = MovementType.AdjustmentIn,
            quantity = 10m,
            reasonCode = "OPENING",
            notes = "Initial stock for CRUD test"
        }, $"adj-open-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.Created, adjRes.StatusCode);

        var custRes = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/customers", new
        {
            name = "History Customer",
            city = "Baghdad",
            iqdCreditLimit = 500000m,
            usdCreditLimit = 500m
        });
        var cust = (await custRes.Content.ReadFromJsonAsync<CustomerDto>(TradeCoreWebFactory.JsonOptions))!;

        var saleRes = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/sales-invoices", new
        {
            customerId = cust.Id,
            warehouseId = factory.TenantAWh1Id,
            currencyCode = CurrencyCode.IQD,
            paidAmount = 10000m,
            creditOverrideRequested = false,
            invoiceExchangeRate = 1m,
            lines = new[] { new { productId = prod.Id, quantity = 1m } }
        }, $"crud-sale-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.Created, saleRes.StatusCode);
        var sale = (await saleRes.Content.ReadFromJsonAsync<SalesInvoiceDto>(TradeCoreWebFactory.JsonOptions))!;

        // Both updates start from the same valid token; only one may commit.
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = UpdateProductAsync("Concurrent edit A", 11000m);
        var second = UpdateProductAsync("Concurrent edit B", 12000m);
        start.SetResult();
        var edits = await Task.WhenAll(first, second);
        using var firstEdit = edits[0];
        using var secondEdit = edits[1];
        var winner = Assert.Single(edits, response => response.StatusCode == HttpStatusCode.OK);
        Assert.Single(edits, response => response.StatusCode == HttpStatusCode.Conflict);

        var updated = (await winner.Content.ReadFromJsonAsync<ProductCatalogItemDto>(TradeCoreWebFactory.JsonOptions))!;
        Assert.Equal(winner == firstEdit ? "Concurrent edit A" : "Concurrent edit B", updated.Name);
        Assert.NotEqual(prod.RowVersion, updated.RowVersion);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var stored = await db.Products.IgnoreQueryFilters().AsNoTracking()
                .SingleAsync(p => p.TenantId == factory.TenantAId && p.Id == prod.Id);
            Assert.Equal(updated.Name, stored.Name);
            Assert.Equal(winner == firstEdit ? 11000m : 12000m, stored.IqdPrice);
            Assert.Equal(Convert.FromBase64String(updated.RowVersion), stored.RowVersion);
        }

        async Task<HttpResponseMessage> UpdateProductAsync(string name, decimal iqdPrice)
        {
            await start.Task;
            return await SendAuthorizedAsync(owner, HttpMethod.Put, csrf, $"/api/v1/products/{prod.Id}", new
            {
                sku = prod.Sku,
                barcode = prod.Barcode,
                name,
                uom = prod.Uom,
                iqdPrice,
                usdPrice = 7.50m,
                reorderLevel = 6m,
                rowVersion = prod.RowVersion
            });
        }

        // Stale RowVersion must fail with 409 Conflict (US-04)
        var putStale = await SendAuthorizedAsync(owner, HttpMethod.Put, csrf, $"/api/v1/products/{prod.Id}", new
        {
            sku = prod.Sku,
            barcode = prod.Barcode,
            name = "Stale Overwrite Attempt",
            uom = prod.Uom,
            iqdPrice = 12000m,
            usdPrice = 8.00m,
            reorderLevel = 6m,
            rowVersion = prod.RowVersion
        });
        Assert.Equal(HttpStatusCode.Conflict, putStale.StatusCode);

        var blockedArchive = await SendAuthorizedAsync(owner, HttpMethod.Delete, csrf, $"/api/v1/products/{prod.Id}");
        Assert.Equal(HttpStatusCode.Conflict, blockedArchive.StatusCode);

        using var clearStock = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/inventory/adjustments", new
        {
            productId = prod.Id,
            warehouseId = factory.TenantAWh1Id,
            adjustmentType = MovementType.AdjustmentOut,
            quantity = 9m,
            reasonCode = "DAMAGE",
            notes = "Clear remaining stock before archive"
        }, $"adj-clear-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.Created, clearStock.StatusCode);

        // Once stock is cleared, soft archive still preserves historical SalesInvoiceLines.
        var delRes = await SendAuthorizedAsync(owner, HttpMethod.Delete, csrf, $"/api/v1/products/{prod.Id}");
        Assert.Equal(HttpStatusCode.NoContent, delRes.StatusCode);

        // Archived product hidden from active catalog, new sale blocked, historical invoice print still works
        var activeProducts = (await owner.GetFromJsonAsync<List<ProductCatalogItemDto>>("/api/v1/products", TradeCoreWebFactory.JsonOptions))!;
        Assert.DoesNotContain(activeProducts, p => p.Id == prod.Id);

        var blockedSale = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/sales-invoices", new
        {
            customerId = cust.Id,
            warehouseId = factory.TenantAWh1Id,
            currencyCode = CurrencyCode.IQD,
            paidAmount = 0m,
            creditOverrideRequested = false,
            invoiceExchangeRate = 1m,
            lines = new[] { new { productId = prod.Id, quantity = 1m } }
        }, $"archived-sale-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.NotFound, blockedSale.StatusCode);

        var printResp = await owner.GetAsync($"/api/v1/sales-invoices/{sale.Id}/print");
        Assert.Equal(HttpStatusCode.OK, printResp.StatusCode);
    }

    [Fact]
    public async Task WarehouseCustomerSupplier_CrudSoftArchive_And_StockAdjustment_WorkEndToEnd()
    {
        var (owner, csrf) = await factory.CreateAuthenticatedClientAsync(TradeCoreWebFactory.TenantAOwnerEmail);
        var (clerk, clerkCsrf) = await factory.CreateAuthenticatedClientAsync(TradeCoreWebFactory.TenantAClerkEmail);

        // Warehouse Create / Update / Archive
        var whCreate = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/warehouses", new
        {
            name = $"مخزن فرعي {Guid.NewGuid():N}"[..20],
            location = "بغداد - الكرادة"
        });
        Assert.Equal(HttpStatusCode.Created, whCreate.StatusCode);
        var wh = (await whCreate.Content.ReadFromJsonAsync<WarehouseDto>(TradeCoreWebFactory.JsonOptions))!;

        var whUpdate = await SendAuthorizedAsync(owner, HttpMethod.Put, csrf, $"/api/v1/warehouses/{wh.Id}", new
        {
            name = wh.Name + " محدث",
            location = "بغداد - المنصور"
        });
        Assert.Equal(HttpStatusCode.OK, whUpdate.StatusCode);

        // Seed product & adjust stock IN into the new warehouse -> archiving warehouse with stock > 0 blocked (409)
        var prodRes = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/products", new
        {
            sku = $"ADJ-{Guid.NewGuid():N}"[..16],
            barcode = (string?)null,
            name = "Adjustment Item",
            uom = "Box",
            iqdPrice = 5000m,
            usdPrice = 3.50m,
            initialUnitCost = 4000m,
            costCurrencyCode = CurrencyCode.IQD,
            reorderLevel = 2m
        });
        var prod = (await prodRes.Content.ReadFromJsonAsync<ProductDto>(TradeCoreWebFactory.JsonOptions))!;

        // SalesClerk forbidden from stock adjustments
        var clerkAdj = await TradeCoreWebFactory.PostAuthorizedAsync(clerk, clerkCsrf, "/api/v1/inventory/adjustments", new
        {
            productId = prod.Id,
            warehouseId = wh.Id,
            adjustmentType = MovementType.AdjustmentIn,
            quantity = 5m,
            reasonCode = "FOUND",
            notes = "Unauthorized attempt"
        }, $"adj-clerk-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.Forbidden, clerkAdj.StatusCode);

        var adjInKey = $"adj-in-{Guid.NewGuid():N}";
        var adjIn1 = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/inventory/adjustments", new
        {
            productId = prod.Id,
            warehouseId = wh.Id,
            adjustmentType = MovementType.AdjustmentIn,
            quantity = 5m,
            reasonCode = "FOUND",
            notes = "Found 5 boxes"
        }, adjInKey);
        Assert.Equal(HttpStatusCode.Created, adjIn1.StatusCode);

        // Idempotent replay does NOT double adjust
        var adjIn2 = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/inventory/adjustments", new
        {
            productId = prod.Id,
            warehouseId = wh.Id,
            adjustmentType = MovementType.AdjustmentIn,
            quantity = 5m,
            reasonCode = "FOUND",
            notes = "Found 5 boxes"
        }, adjInKey);
        Assert.Equal(HttpStatusCode.Created, adjIn2.StatusCode);
        var adjDto = (await adjIn2.Content.ReadFromJsonAsync<AdjustStockResultDto>(TradeCoreWebFactory.JsonOptions))!;
        Assert.Equal(5m, adjDto.NewBalance);

        // Archiving warehouse with positive stock must fail 409
        var whDelBlocked = await SendAuthorizedAsync(owner, HttpMethod.Delete, csrf, $"/api/v1/warehouses/{wh.Id}");
        Assert.Equal(HttpStatusCode.Conflict, whDelBlocked.StatusCode);

        // Adjust out more than balance -> 409; exact 5 -> balance 0 -> warehouse archive 204
        var adjOver = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/inventory/adjustments", new
        {
            productId = prod.Id,
            warehouseId = wh.Id,
            adjustmentType = MovementType.AdjustmentOut,
            quantity = 6m,
            reasonCode = "DAMAGE",
            notes = "Over withdrawal"
        }, $"adj-over-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.Conflict, adjOver.StatusCode);

        var adjOut = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/inventory/adjustments", new
        {
            productId = prod.Id,
            warehouseId = wh.Id,
            adjustmentType = MovementType.AdjustmentOut,
            quantity = 5m,
            reasonCode = "DAMAGE",
            notes = "Clear stock before archive"
        }, $"adj-out-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.Created, adjOut.StatusCode);

        var whDelOk = await SendAuthorizedAsync(owner, HttpMethod.Delete, csrf, $"/api/v1/warehouses/{wh.Id}");
        Assert.Equal(HttpStatusCode.NoContent, whDelOk.StatusCode);

        // Customer Update & Soft-Archive
        var custCreate = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/customers", new
        {
            name = "Cust Before",
            city = "Baghdad",
            iqdCreditLimit = 100000m,
            usdCreditLimit = 100m
        });
        var cust = (await custCreate.Content.ReadFromJsonAsync<CustomerDto>(TradeCoreWebFactory.JsonOptions))!;

        var custPut = await SendAuthorizedAsync(owner, HttpMethod.Put, csrf, $"/api/v1/customers/{cust.Id}", new
        {
            name = "Cust After",
            city = "Basra",
            iqdCreditLimit = 250000m,
            usdCreditLimit = 250m
        });
        Assert.Equal(HttpStatusCode.OK, custPut.StatusCode);

        var custDel = await SendAuthorizedAsync(owner, HttpMethod.Delete, csrf, $"/api/v1/customers/{cust.Id}");
        Assert.Equal(HttpStatusCode.NoContent, custDel.StatusCode);
        var activeCusts = (await owner.GetFromJsonAsync<List<CustomerDto>>("/api/v1/customers", TradeCoreWebFactory.JsonOptions))!;
        Assert.DoesNotContain(activeCusts, c => c.Id == cust.Id);

        // Supplier Update & Soft-Archive
        var supCreate = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/suppliers", new
        {
            name = "Sup Before",
            contact = "0770"
        });
        var sup = (await supCreate.Content.ReadFromJsonAsync<SupplierDto>(TradeCoreWebFactory.JsonOptions))!;

        var supPut = await SendAuthorizedAsync(owner, HttpMethod.Put, csrf, $"/api/v1/suppliers/{sup.Id}", new
        {
            name = "Sup After",
            contact = "0780"
        });
        Assert.Equal(HttpStatusCode.OK, supPut.StatusCode);

        var supDel = await SendAuthorizedAsync(owner, HttpMethod.Delete, csrf, $"/api/v1/suppliers/{sup.Id}");
        Assert.Equal(HttpStatusCode.NoContent, supDel.StatusCode);
        var activeSups = (await owner.GetFromJsonAsync<List<SupplierDto>>("/api/v1/suppliers", TradeCoreWebFactory.JsonOptions))!;
        Assert.DoesNotContain(activeSups, s => s.Id == sup.Id);
    }
}
