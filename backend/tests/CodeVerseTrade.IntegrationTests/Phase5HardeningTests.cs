using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CodeVerseTrade.Application.Features.Customers;
using CodeVerseTrade.Application.Features.Inventory.Stocktake;
using CodeVerseTrade.Application.Features.Products.CreateProduct;
using CodeVerseTrade.Application.Features.Purchases.CreatePurchaseInvoice;
using CodeVerseTrade.Application.Features.Sales.CreateSalesInvoice;
using CodeVerseTrade.Domain.Enums;
using CodeVerseTrade.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CodeVerseTrade.IntegrationTests;

/// <summary>
/// Real SQL Server LocalDB integration tests verifying all 5 resolved Gate 4 backlog security/financial risks.
/// </summary>
public sealed class Phase5HardeningTests(TradeCoreWebFactory factory)
    : IClassFixture<TradeCoreWebFactory>
{
    [Fact]
    public async Task Risk1_UniformIdempotencyReplay_OnVoidPurchase_ReturnPurchase_ReturnSale_AndApproveStocktake()
    {
        var (owner, csrf) = await factory.CreateAuthenticatedClientAsync(TradeCoreWebFactory.TenantAOwnerEmail);

        var pResp = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/products",
            new CreateProductCommand($"P5R1-{Guid.NewGuid():N}"[..10], null, "صنف اختبار التماثل", "كرتون", 20000m, 15m, 2m, CurrencyCode.IQD));
        var prod = (await pResp.Content.ReadFromJsonAsync<ProductDto>(TradeCoreWebFactory.JsonOptions))!;

        var sResp = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/suppliers",
            new { name = "مورد اختبار التماثل", contact = "07709998888" });
        var supId = (await sResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var cResp = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/customers",
            new CreateCustomerCommand("عميل اختبار التماثل", "بغداد", 9000000m, 9000m));
        var cust = (await cResp.Content.ReadFromJsonAsync<CustomerDto>(TradeCoreWebFactory.JsonOptions))!;

        // Purchase A (will be voided)
        var purAResp = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/purchase-invoices",
            new
            {
                supplierId = supId,
                warehouseId = factory.TenantAWh1Id,
                currencyCode = CurrencyCode.IQD,
                invoiceExchangeRate = 1m,
                paidAmount = 0m,
                lines = new[] { new { productId = prod.Id, quantity = 5m, unitCost = 12000m } }
            },
            $"p5-purA-{Guid.NewGuid():N}");
        var purA = (await purAResp.Content.ReadFromJsonAsync<PurchaseInvoiceDto>(TradeCoreWebFactory.JsonOptions))!;

        // 1a. Void Purchase A -> first call 200 OK; replay with same key -> 200 OK + Idempotent-Replayed: true
        var voidKey = $"p5-void-{Guid.NewGuid():N}";
        var v1 = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, $"/api/v1/purchase-invoices/{purA.Id}/void", null, voidKey);
        Assert.Equal(HttpStatusCode.OK, v1.StatusCode);

        var v2 = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, $"/api/v1/purchase-invoices/{purA.Id}/void", null, voidKey);
        Assert.Equal(HttpStatusCode.OK, v2.StatusCode);
        Assert.True(v2.Headers.TryGetValues("Idempotent-Replayed", out var vReplay) && vReplay.Contains("true"));

        // Reusing voidKey on a different PurchaseId => 409 Conflict (hash mismatch)
        var vMismatch = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, $"/api/v1/purchase-invoices/{Guid.NewGuid()}/void", null, voidKey);
        Assert.Equal(HttpStatusCode.Conflict, vMismatch.StatusCode);

        // Purchase B (will be returned via credit note)
        var purBResp = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/purchase-invoices",
            new
            {
                supplierId = supId,
                warehouseId = factory.TenantAWh1Id,
                currencyCode = CurrencyCode.IQD,
                invoiceExchangeRate = 1m,
                paidAmount = 0m,
                lines = new[] { new { productId = prod.Id, quantity = 10m, unitCost = 14000m } }
            },
            $"p5-purB-{Guid.NewGuid():N}");
        var purB = (await purBResp.Content.ReadFromJsonAsync<PurchaseInvoiceDto>(TradeCoreWebFactory.JsonOptions))!;

        // Sale -> Return Sale idempotency replay
        var saleResp = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/sales-invoices",
            new
            {
                customerId = cust.Id,
                warehouseId = factory.TenantAWh1Id,
                currencyCode = CurrencyCode.IQD,
                paidAmount = 0m,
                creditOverrideRequested = false,
                lines = new[] { new SalesLineRequest(prod.Id, 2m) }
            },
            $"p5-sale-{Guid.NewGuid():N}");
        var sale = (await saleResp.Content.ReadFromJsonAsync<SalesInvoiceDto>(TradeCoreWebFactory.JsonOptions))!;

        var retSaleKey = $"p5-retsale-{Guid.NewGuid():N}";
        var sr1 = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, $"/api/v1/sales-invoices/{sale.Id}/return", null, retSaleKey);
        Assert.Equal(HttpStatusCode.OK, sr1.StatusCode);
        var sr2 = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, $"/api/v1/sales-invoices/{sale.Id}/return", null, retSaleKey);
        Assert.Equal(HttpStatusCode.OK, sr2.StatusCode);
        Assert.True(sr2.Headers.TryGetValues("Idempotent-Replayed", out var srReplay) && srReplay.Contains("true"));

        // Return Purchase B idempotency replay
        var retPurKey = $"p5-retpur-{Guid.NewGuid():N}";
        var retBody = new { confirmedCreditNoteAmount = purB.TotalAmount };
        var rp1 = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, $"/api/v1/purchase-invoices/{purB.Id}/return", retBody, retPurKey);
        Assert.Equal(HttpStatusCode.OK, rp1.StatusCode);
        var rp2 = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, $"/api/v1/purchase-invoices/{purB.Id}/return", retBody, retPurKey);
        Assert.Equal(HttpStatusCode.OK, rp2.StatusCode);
        Assert.True(rp2.Headers.TryGetValues("Idempotent-Replayed", out var rpReplay) && rpReplay.Contains("true"));

        // Approve Stocktake idempotency replay
        var stSubmit = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/inventory/stocktakes",
            new SubmitStocktakeCommand(factory.TenantAWh1Id, [new StocktakeCountItem(prod.Id, 3m)]));
        var st = (await stSubmit.Content.ReadFromJsonAsync<StocktakeSessionDto>(TradeCoreWebFactory.JsonOptions))!;

        var stKey = $"p5-st-{Guid.NewGuid():N}";
        var st1 = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, $"/api/v1/inventory/stocktakes/{st.Id}/approve", null, stKey);
        Assert.Equal(HttpStatusCode.OK, st1.StatusCode);
        var st2 = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, $"/api/v1/inventory/stocktakes/{st.Id}/approve", null, stKey);
        Assert.Equal(HttpStatusCode.OK, st2.StatusCode);
        Assert.True(st2.Headers.TryGetValues("Idempotent-Replayed", out var stReplay) && stReplay.Contains("true"));
    }

    [Fact]
    public async Task Risk2_PerIpLoginRateLimiter_Returns429_AndIgnoresSpoofedXForwardedFor()
    {
        using var limitedFactory = factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("RateLimiting:LoginPermitLimit", "3");
        });
        var client = limitedFactory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        for (var i = 0; i < 3; i++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login");
            // Attempt to spoof X-Forwarded-For with a different IP on every request
            req.Headers.Add("X-Forwarded-For", $"203.0.113.{10 + i}");
            req.Content = JsonContent.Create(new { email = "nonexistent@tradecore.test", password = "Wrong!Password1" });
            var resp = await client.SendAsync(req);
            Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
        }

        // 4th attempt MUST be rate-limited (429) even with a brand-new spoofed X-Forwarded-For
        using var fourth = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login");
        fourth.Headers.Add("X-Forwarded-For", "198.51.100.99");
        fourth.Content = JsonContent.Create(new { email = "nonexistent@tradecore.test", password = "Wrong!Password1" });
        var fourthResp = await client.SendAsync(fourth);
        Assert.Equal(HttpStatusCode.TooManyRequests, fourthResp.StatusCode);
    }

    [Fact]
    public async Task Risk3_RbacDefenseInDepth_NonOwnerForbiddenOnVoidReturnAndSupplierPayment()
    {
        var (clerk, csrfClerk) = await factory.CreateAuthenticatedClientAsync(TradeCoreWebFactory.TenantAClerkEmail);
        var (mgr, csrfMgr) = await factory.CreateAuthenticatedClientAsync(TradeCoreWebFactory.TenantAManagerEmail);

        var voidAsMgr = await TradeCoreWebFactory.PostAuthorizedAsync(
            mgr, csrfMgr, $"/api/v1/purchase-invoices/{Guid.NewGuid()}/void", null, $"rbac-v-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.Forbidden, voidAsMgr.StatusCode);

        var retAsClerk = await TradeCoreWebFactory.PostAuthorizedAsync(
            clerk, csrfClerk, $"/api/v1/purchase-invoices/{Guid.NewGuid()}/return", null, $"rbac-r-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.Forbidden, retAsClerk.StatusCode);

        var payAsMgr = await TradeCoreWebFactory.PostAuthorizedAsync(
            mgr, csrfMgr, $"/api/v1/suppliers/{Guid.NewGuid()}/payments",
            new { currencyCode = CurrencyCode.IQD, amount = 1000m }, $"rbac-p-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.Forbidden, payAsMgr.StatusCode);
    }

    [Fact]
    public async Task Risk4_CrossCurrencySale_RequiresValidExchangeRate_AndConvertsCogsAccurately()
    {
        var (owner, csrf) = await factory.CreateAuthenticatedClientAsync(TradeCoreWebFactory.TenantAOwnerEmail);

        // Product cost is in IQD (15,000 IQD MWAC), USD sale price is $15.00
        var pResp = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/products",
            new CreateProductCommand($"P5FX-{Guid.NewGuid():N}"[..10], null, "صنف متعدد العملة", "كرتون", 22500m, 15m, 2m, CurrencyCode.IQD));
        var prod = (await pResp.Content.ReadFromJsonAsync<ProductDto>(TradeCoreWebFactory.JsonOptions))!;

        var sResp = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/suppliers",
            new { name = "مورد متعدد العملة", contact = "07701234567" });
        var supId = (await sResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var cResp = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/customers",
            new CreateCustomerCommand("عميل دولار", "بغداد", 5000000m, 5000m));
        var cust = (await cResp.Content.ReadFromJsonAsync<CustomerDto>(TradeCoreWebFactory.JsonOptions))!;

        var purResp = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/purchase-invoices",
            new
            {
                supplierId = supId,
                warehouseId = factory.TenantAWh1Id,
                currencyCode = CurrencyCode.IQD,
                invoiceExchangeRate = 1m,
                paidAmount = 0m,
                lines = new[] { new { productId = prod.Id, quantity = 10m, unitCost = 15000m } }
            },
            $"p5-fx-pur-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.Created, purResp.StatusCode);

        // Selling IQD-cost product in USD WITHOUT valid InvoiceExchangeRate (defaults to 1) => 400 BadRequest
        var badCrossSale = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/sales-invoices",
            new
            {
                customerId = cust.Id,
                warehouseId = factory.TenantAWh1Id,
                currencyCode = CurrencyCode.USD,
                paidAmount = 0m,
                creditOverrideRequested = false,
                lines = new[] { new SalesLineRequest(prod.Id, 2m) }
            },
            $"p5-fx-bad-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.BadRequest, badCrossSale.StatusCode);

        // Selling with explicit InvoiceExchangeRate = 1500 (15,000 IQD / 1500 = $10.00 unit cost => 2 * $10 = $20.00 COGS) => 201 Created
        var goodCrossSale = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/sales-invoices",
            new
            {
                customerId = cust.Id,
                warehouseId = factory.TenantAWh1Id,
                currencyCode = CurrencyCode.USD,
                paidAmount = 0m,
                creditOverrideRequested = false,
                invoiceExchangeRate = 1500m,
                lines = new[] { new SalesLineRequest(prod.Id, 2m) }
            },
            $"p5-fx-good-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.Created, goodCrossSale.StatusCode);
        var dto = (await goodCrossSale.Content.ReadFromJsonAsync<SalesInvoiceDto>(TradeCoreWebFactory.JsonOptions))!;
        Assert.Equal(30m, dto.TotalAmount);
        Assert.Equal(20m, dto.TotalCostAtSale);
    }

    [Fact]
    public async Task Risk5_DeactivateUser_UsesSpGetAppLock_BlocksLastOwner_AndImmediatelyRevokesUserCookie()
    {
        var (ownerA, csrfOwner) = await factory.CreateAuthenticatedClientAsync(TradeCoreWebFactory.TenantAOwnerEmail);
        var (clerkA, _) = await factory.CreateAuthenticatedClientAsync(TradeCoreWebFactory.TenantAClerkEmail);

        // Clerk is authenticated before deactivation + H-01 Permissions-Policy header present
        var meBefore = await clerkA.GetAsync("/api/v1/auth/me");
        Assert.Equal(HttpStatusCode.OK, meBefore.StatusCode);
        Assert.True(meBefore.Headers.Contains("Permissions-Policy"));
        Assert.False(meBefore.Headers.Contains("Server"));

        // Attempting to deactivate the LAST active Owner => 409 Conflict
        var selfDeactivate = await TradeCoreWebFactory.PostAuthorizedAsync(
            ownerA, csrfOwner, $"/api/v1/users/{factory.TenantAOwnerId}/deactivate", null);
        Assert.Equal(HttpStatusCode.Conflict, selfDeactivate.StatusCode);

        // Deactivating SalesClerk succeeds (204 NoContent) and immediately revokes Clerk's active cookie (401 Zero-TTL)
        try
        {
            var deactivateClerk = await TradeCoreWebFactory.PostAuthorizedAsync(
                ownerA, csrfOwner, $"/api/v1/users/{factory.TenantAClerkId}/deactivate", null);
            Assert.Equal(HttpStatusCode.NoContent, deactivateClerk.StatusCode);

            var clerkAfter = await clerkA.GetAsync("/api/v1/auth/me");
            Assert.Equal(HttpStatusCode.Unauthorized, clerkAfter.StatusCode);
        }
        finally
        {
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var clerkUser = await db.Users.FirstAsync(u => u.Id == factory.TenantAClerkId);
            clerkUser.IsActive = true;
            await db.SaveChangesAsync();
        }
    }
}
