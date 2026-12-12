using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CodeVerseTrade.Application.Features.Customers;
using CodeVerseTrade.Application.Features.Products;
using CodeVerseTrade.Application.Features.Products.CreateProduct;
using CodeVerseTrade.Application.Features.Purchases;
using CodeVerseTrade.Application.Features.Suppliers;
using CodeVerseTrade.Domain.Common;
using CodeVerseTrade.Domain.Enums;
using Xunit;

namespace CodeVerseTrade.IntegrationTests;

public sealed class OwnerAcceptanceRegressionTests(TradeCoreWebFactory factory)
    : IClassFixture<TradeCoreWebFactory>
{
    [Fact]
    public async Task PurchaseStatus_TransitionsToPartiallySold_AfterSubsequentSale_AndBlocksVoidAllowingReturn()
    {
        var (owner, csrf) = await factory.CreateAuthenticatedClientAsync(TradeCoreWebFactory.TenantAOwnerEmail);

        var prodRes = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/products", new
        {
            sku = $"PUR-ST-{Guid.NewGuid():N}"[..16],
            barcode = (string?)null,
            name = "Purchase Status Test Product",
            uom = "Carton",
            iqdPrice = 15000m,
            usdPrice = 10.00m,
            initialUnitCost = 0m,
            costCurrencyCode = CurrencyCode.IQD,
            reorderLevel = 5m
        });
        Assert.Equal(HttpStatusCode.Created, prodRes.StatusCode);
        var prod = (await prodRes.Content.ReadFromJsonAsync<ProductDto>(TradeCoreWebFactory.JsonOptions))!;

        var supRes = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/suppliers", new
        {
            name = "Status Check Supplier",
            contact = "Baghdad"
        });
        var sup = (await supRes.Content.ReadFromJsonAsync<SupplierDto>(TradeCoreWebFactory.JsonOptions))!;

        var purRes = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/purchase-invoices", new
        {
            supplierId = sup.Id,
            warehouseId = factory.TenantAWh1Id,
            currencyCode = CurrencyCode.IQD,
            invoiceExchangeRate = 1m,
            paidAmount = 0m,
            lines = new[] { new { productId = prod.Id, quantity = 10m, unitCost = 10000m } }
        }, $"pur-st-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.Created, purRes.StatusCode);
        var purId = (await purRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var beforeSale = (await owner.GetFromJsonAsync<PagedResult<PurchaseInvoiceSummaryDto>>(
            "/api/v1/purchase-invoices?page=1&pageSize=50", TradeCoreWebFactory.JsonOptions))!;
        var beforeRow = beforeSale.Items.Single(p => p.Id == purId);
        Assert.Equal(PurchaseStatus.Unallocated, beforeRow.Status);
        Assert.Equal(1, beforeRow.ItemCount);

        var custRes = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/customers", new
        {
            name = "Status Check Customer",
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
            paidAmount = 30000m,
            creditOverrideRequested = false,
            invoiceExchangeRate = 1m,
            lines = new[] { new { productId = prod.Id, quantity = 2m } }
        }, $"sale-st-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.Created, saleRes.StatusCode);

        var afterSale = (await owner.GetFromJsonAsync<PagedResult<PurchaseInvoiceSummaryDto>>(
            "/api/v1/purchase-invoices?page=1&pageSize=50", TradeCoreWebFactory.JsonOptions))!;
        var afterRow = afterSale.Items.Single(p => p.Id == purId);
        Assert.Equal(PurchaseStatus.PartiallySold, afterRow.Status);

        var voidRes = await TradeCoreWebFactory.PostAuthorizedAsync(
            owner, csrf, $"/api/v1/purchase-invoices/{purId}/void", null, $"void-st-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.Conflict, voidRes.StatusCode);

        var retRes = await TradeCoreWebFactory.PostAuthorizedAsync(
            owner, csrf, $"/api/v1/purchase-invoices/{purId}/return",
            new { confirmedCreditNoteAmount = 100000m }, $"ret-st-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.OK, retRes.StatusCode);
    }

    [Fact]
    public async Task RbacForbidden_ReturnsStructuredArabicProblemDetails_AndPreservesServerEnforcement()
    {
        var (clerk, clerkCsrf) = await factory.CreateAuthenticatedClientAsync(TradeCoreWebFactory.TenantAClerkEmail);

        var prodAttempt = await TradeCoreWebFactory.PostAuthorizedAsync(clerk, clerkCsrf, "/api/v1/products", new
        {
            sku = "FORBIDDEN-1",
            barcode = (string?)null,
            name = "Forbidden Product",
            uom = "Box",
            iqdPrice = 1000m,
            usdPrice = 1m,
            initialUnitCost = 500m,
            costCurrencyCode = CurrencyCode.IQD,
            reorderLevel = 1m
        });
        Assert.Equal(HttpStatusCode.Forbidden, prodAttempt.StatusCode);
        var prodBody = await prodAttempt.Content.ReadAsStringAsync();
        Assert.Contains("غير مصرح بالوصول", prodBody);
        Assert.Contains("الصلاحية", prodBody);

        var supPayAttempt = await TradeCoreWebFactory.PostAuthorizedAsync(
            clerk,
            clerkCsrf,
            $"/api/v1/suppliers/{Guid.NewGuid()}/payments",
            new { currencyCode = CurrencyCode.IQD, amount = 1000m },
            $"clerk-pay-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.Forbidden, supPayAttempt.StatusCode);
        var supPayBody = await supPayAttempt.Content.ReadAsStringAsync();
        Assert.Contains("غير مصرح بالوصول", supPayBody);
    }

    [Fact]
    public async Task ArabicLocalization_ReceiptsUseArabicDefaultDescription_AndInvalidLoginIsArabic()
    {
        using var anon = factory.CreateClient();
        var badLogin = await anon.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email = TradeCoreWebFactory.TenantAOwnerEmail,
            password = "WrongPassword!999"
        });
        Assert.Equal(HttpStatusCode.Unauthorized, badLogin.StatusCode);
        var loginBody = await badLogin.Content.ReadAsStringAsync();
        Assert.Contains("البريد الإلكتروني أو كلمة المرور غير صحيحة", loginBody);

        var (owner, csrf) = await factory.CreateAuthenticatedClientAsync(TradeCoreWebFactory.TenantAOwnerEmail);
        var custRes = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/customers", new
        {
            name = "Arabic Receipt Customer",
            city = "بغداد",
            iqdCreditLimit = 100000m,
            usdCreditLimit = 100m
        });
        var cust = (await custRes.Content.ReadFromJsonAsync<CustomerDto>(TradeCoreWebFactory.JsonOptions))!;

        var rcptRes = await TradeCoreWebFactory.PostAuthorizedAsync(
            owner,
            csrf,
            $"/api/v1/customers/{cust.Id}/receipts",
            new { currencyCode = CurrencyCode.IQD, amount = 25000m },
            $"ar-rcpt-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.Created, rcptRes.StatusCode);

        var stmt = (await owner.GetFromJsonAsync<CustomerStatementDto>(
            $"/api/v1/customers/{cust.Id}/statement?currency=IQD", TradeCoreWebFactory.JsonOptions))!;
        Assert.Contains(stmt.Lines, l => l.Description == "سند قبض من عميل");
    }

    [Fact]
    public async Task InventoryReconciliation_AllWarehouseBalancesSumToAuthoritativeTotalStock()
    {
        var (owner, csrf) = await factory.CreateAuthenticatedClientAsync(TradeCoreWebFactory.TenantAOwnerEmail);

        var prodRes = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/products", new
        {
            sku = $"REC-{Guid.NewGuid():N}"[..16],
            barcode = (string?)null,
            name = "Reconcile Item",
            uom = "Carton",
            iqdPrice = 10000m,
            usdPrice = 7m,
            initialUnitCost = 6000m,
            costCurrencyCode = CurrencyCode.IQD,
            reorderLevel = 5m
        });
        var prod = (await prodRes.Content.ReadFromJsonAsync<ProductDto>(TradeCoreWebFactory.JsonOptions))!;

        var adj = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/inventory/adjustments", new
        {
            productId = prod.Id,
            warehouseId = factory.TenantAWh1Id,
            adjustmentType = MovementType.AdjustmentIn,
            quantity = 30m,
            reasonCode = "INIT",
            notes = "Reconcile seed"
        }, $"rec-adj-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.Created, adj.StatusCode);

        var trf = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/inventory/transfers", new
        {
            productId = prod.Id,
            fromWarehouseId = factory.TenantAWh1Id,
            toWarehouseId = factory.TenantAWh2Id,
            quantity = 12m
        }, $"rec-trf-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.Created, trf.StatusCode);

        var catalog = (await owner.GetFromJsonAsync<List<ProductCatalogItemDto>>("/api/v1/products", TradeCoreWebFactory.JsonOptions))!;
        var item = catalog.Single(p => p.Id == prod.Id);
        Assert.Equal(18m, item.WarehouseStock[factory.TenantAWh1Id]);
        Assert.Equal(12m, item.WarehouseStock[factory.TenantAWh2Id]);
        Assert.Equal(item.WarehouseStock.Values.Sum(), item.TotalStock);
        Assert.Equal(30m, item.TotalStock);
    }
}
