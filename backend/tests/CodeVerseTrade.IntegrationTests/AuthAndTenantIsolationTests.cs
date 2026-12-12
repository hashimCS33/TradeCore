using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CodeVerseTrade.Application.Features.Customers;
using CodeVerseTrade.Application.Features.Inventory.Stocktake;
using CodeVerseTrade.Application.Features.Products;
using CodeVerseTrade.Application.Features.Products.CreateProduct;
using CodeVerseTrade.Application.Features.Sales.CreateSalesInvoice;
using CodeVerseTrade.Domain.Enums;
using CodeVerseTrade.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CodeVerseTrade.IntegrationTests;

public sealed class AuthAndTenantIsolationTests(TradeCoreWebFactory factory)
    : IClassFixture<TradeCoreWebFactory>
{
    [Fact]
    public async Task Login_SetsHttpOnlyStrictCookie_AndEnforcesCsrfOnMutations()
    {
        var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });

        var loginResp = await client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email = TradeCoreWebFactory.TenantAOwnerEmail,
            password = TradeCoreWebFactory.TestPassword
        });
        Assert.Equal(HttpStatusCode.OK, loginResp.StatusCode);

        var setCookies = loginResp.Headers.GetValues("Set-Cookie").ToList();
        Assert.Contains(setCookies, c => c.Contains("tradecore.auth=", StringComparison.OrdinalIgnoreCase)
            && c.Contains("httponly", StringComparison.OrdinalIgnoreCase)
            && c.Contains("samesite=strict", StringComparison.OrdinalIgnoreCase));

        var loginJson = await loginResp.Content.ReadFromJsonAsync<JsonElement>();
        var csrfToken = loginJson.GetProperty("csrfToken").GetString()!;

        // Mutation WITHOUT X-CSRF-TOKEN => 400 Bad Request
        var noCsrfResp = await client.PostAsJsonAsync("/api/v1/customers", new
        {
            name = "عميل بدون CSRF",
            city = "بغداد",
            iqdCreditLimit = 100000m,
            usdCreditLimit = 100m
        });
        Assert.Equal(HttpStatusCode.BadRequest, noCsrfResp.StatusCode);

        // Mutation WITH X-CSRF-TOKEN => 201 Created
        var withCsrfResp = await TradeCoreWebFactory.PostAuthorizedAsync(
            client,
            csrfToken,
            "/api/v1/customers",
            new { name = "عميل مع CSRF", city = "بغداد", iqdCreditLimit = 100000m, usdCreditLimit = 100m });
        Assert.Equal(HttpStatusCode.Created, withCsrfResp.StatusCode);
    }

    [Fact]
    public async Task ZeroTtlRevocation_LogoutImmediatelyInvalidatesCookie()
    {
        var (client, csrf) = await factory.CreateAuthenticatedClientAsync(TradeCoreWebFactory.TenantAOwnerEmail);

        var meBefore = await client.GetAsync("/api/v1/auth/me");
        Assert.Equal(HttpStatusCode.OK, meBefore.StatusCode);

        var logoutResp = await TradeCoreWebFactory.PostAuthorizedAsync(client, csrf, "/api/v1/auth/logout", null);
        Assert.Equal(HttpStatusCode.NoContent, logoutResp.StatusCode);

        var meAfter = await client.GetAsync("/api/v1/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, meAfter.StatusCode);
    }

    [Fact]
    public async Task CrossTenantIdor_TenantBCannotReadOrTransactAgainstTenantA()
    {
        var (ownerA, csrfA) = await factory.CreateAuthenticatedClientAsync(TradeCoreWebFactory.TenantAOwnerEmail);
        var (ownerB, csrfB) = await factory.CreateAuthenticatedClientAsync(TradeCoreWebFactory.TenantBOwnerEmail);

        // Tenant A creates a product with unique barcode and a customer
        var barcode = $"6281{Guid.NewGuid():N}"[..13];
        var prodResp = await TradeCoreWebFactory.PostAuthorizedAsync(ownerA, csrfA, "/api/v1/products",
            new CreateProductCommand($"SKU-{Guid.NewGuid():N}"[..10], barcode, "منتج خاص بشركة أ", "كرتون", 15000m, 10m, 5m, CurrencyCode.IQD));
        Assert.Equal(HttpStatusCode.Created, prodResp.StatusCode);
        var prodA = await prodResp.Content.ReadFromJsonAsync<ProductDto>(TradeCoreWebFactory.JsonOptions);
        Assert.NotNull(prodA);

        var custResp = await TradeCoreWebFactory.PostAuthorizedAsync(ownerA, csrfA, "/api/v1/customers",
            new CreateCustomerCommand("عميل خاص بشركة أ", "بغداد", 500000m, 500m));
        Assert.Equal(HttpStatusCode.Created, custResp.StatusCode);
        var custA = await custResp.Content.ReadFromJsonAsync<CustomerDto>(TradeCoreWebFactory.JsonOptions);
        Assert.NotNull(custA);

        // Tenant B tries to lookup Tenant A's barcode => 404 NotFound
        var barcodeLookupB = await ownerB.GetAsync($"/api/v1/products/barcode/{barcode}");
        Assert.Equal(HttpStatusCode.NotFound, barcodeLookupB.StatusCode);

        // Tenant B tries to read Tenant A's customer statement => 404 NotFound
        var stmtB = await ownerB.GetAsync($"/api/v1/customers/{custA.Id}/statement?currency=IQD");
        Assert.Equal(HttpStatusCode.NotFound, stmtB.StatusCode);

        // Tenant B tries to create a sale referencing Tenant A's customer/product/warehouse => 404 NotFound
        var crossSaleB = await TradeCoreWebFactory.PostAuthorizedAsync(
            ownerB,
            csrfB,
            "/api/v1/sales-invoices",
            new
            {
                customerId = custA.Id,
                warehouseId = factory.TenantAWh1Id,
                currencyCode = CurrencyCode.IQD,
                paidAmount = 0m,
                creditOverrideRequested = false,
                lines = new[] { new SalesLineRequest(prodA.Id, 1m) }
            },
            idempotencyKey: $"idor-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.NotFound, crossSaleB.StatusCode);
    }

    [Fact]
    public async Task Rbac_SalesClerkForbiddenOnCreditOverrideAndStocktakeApproval_OwnerAllowed()
    {
        var (ownerA, csrfOwner) = await factory.CreateAuthenticatedClientAsync(TradeCoreWebFactory.TenantAOwnerEmail);
        var (clerkA, csrfClerk) = await factory.CreateAuthenticatedClientAsync(TradeCoreWebFactory.TenantAClerkEmail);

        // Seed product + supplier + purchase so stock is available
        var prodResp = await TradeCoreWebFactory.PostAuthorizedAsync(ownerA, csrfOwner, "/api/v1/products",
            new CreateProductCommand($"RBAC-{Guid.NewGuid():N}"[..10], null, "زيت طبخ RBAC", "كرتون", 25000m, 18m, 5m, CurrencyCode.IQD));
        var prod = (await prodResp.Content.ReadFromJsonAsync<ProductDto>(TradeCoreWebFactory.JsonOptions))!;

        var supResp = await TradeCoreWebFactory.PostAuthorizedAsync(ownerA, csrfOwner, "/api/v1/suppliers",
            new { name = "مورد RBAC", contact = "07700000000" });
        var supJson = await supResp.Content.ReadFromJsonAsync<JsonElement>();
        var supId = supJson.GetProperty("id").GetGuid();

        var purResp = await TradeCoreWebFactory.PostAuthorizedAsync(ownerA, csrfOwner, "/api/v1/purchase-invoices",
            new
            {
                supplierId = supId,
                warehouseId = factory.TenantAWh1Id,
                currencyCode = CurrencyCode.IQD,
                invoiceExchangeRate = 1m,
                paidAmount = 0m,
                lines = new[] { new { productId = prod.Id, quantity = 20m, unitCost = 20000m } }
            },
            idempotencyKey: $"rbac-pur-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.Created, purResp.StatusCode);

        // Customer with low IQD credit limit (10,000 IQD)
        var custResp = await TradeCoreWebFactory.PostAuthorizedAsync(ownerA, csrfOwner, "/api/v1/customers",
            new CreateCustomerCommand("عميل سقف منخفض", "بغداد", 10000m, 10m));
        var cust = (await custResp.Content.ReadFromJsonAsync<CustomerDto>(TradeCoreWebFactory.JsonOptions))!;

        // SalesClerk attempts over-limit credit sale WITH creditOverrideRequested=true => 403 Forbidden (BUG-007)
        var clerkSale = await TradeCoreWebFactory.PostAuthorizedAsync(clerkA, csrfClerk, "/api/v1/sales-invoices",
            new
            {
                customerId = cust.Id,
                warehouseId = factory.TenantAWh1Id,
                currencyCode = CurrencyCode.IQD,
                paidAmount = 0m,
                creditOverrideRequested = true,
                lines = new[] { new SalesLineRequest(prod.Id, 2m) } // 50,000 IQD > 10,000 limit
            },
            idempotencyKey: $"rbac-clerk-sale-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.Forbidden, clerkSale.StatusCode);

        // Owner approves the same over-limit sale => 201 Created
        var ownerSale = await TradeCoreWebFactory.PostAuthorizedAsync(ownerA, csrfOwner, "/api/v1/sales-invoices",
            new
            {
                customerId = cust.Id,
                warehouseId = factory.TenantAWh1Id,
                currencyCode = CurrencyCode.IQD,
                paidAmount = 0m,
                creditOverrideRequested = true,
                lines = new[] { new SalesLineRequest(prod.Id, 2m) }
            },
            idempotencyKey: $"rbac-owner-sale-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.Created, ownerSale.StatusCode);

        // Owner submits stocktake; SalesClerk tries to approve => 403 Forbidden
        var stResp = await TradeCoreWebFactory.PostAuthorizedAsync(ownerA, csrfOwner, "/api/v1/inventory/stocktakes",
            new SubmitStocktakeCommand(factory.TenantAWh1Id, [new StocktakeCountItem(prod.Id, 18m)]));
        Assert.Equal(HttpStatusCode.Created, stResp.StatusCode);
        var st = (await stResp.Content.ReadFromJsonAsync<StocktakeSessionDto>(TradeCoreWebFactory.JsonOptions))!;

        var clerkApprove = await TradeCoreWebFactory.PostAuthorizedAsync(
            clerkA, csrfClerk, $"/api/v1/inventory/stocktakes/{st.Id}/approve", null, $"st-clerk-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.Forbidden, clerkApprove.StatusCode);
    }

    [Fact]
    public async Task InactiveTenant_ImmediatelyRejectsAuthenticatedRequestsWith403()
    {
        var (ownerB, _) = await factory.CreateAuthenticatedClientAsync(TradeCoreWebFactory.TenantBOwnerEmail);
        var before = await ownerB.GetAsync("/api/v1/dashboard");
        Assert.Equal(HttpStatusCode.OK, before.StatusCode);

        // Suspend Tenant B directly in DB
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var tenantB = await db.Tenants.FirstAsync(t => t.Id == factory.TenantBId);
            tenantB.IsActive = false;
            await db.SaveChangesAsync();
        }

        try
        {
            var after = await ownerB.GetAsync("/api/v1/dashboard");
            Assert.Equal(HttpStatusCode.Forbidden, after.StatusCode);
        }
        finally
        {
            // Restore Tenant B active status for other tests
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var tenantB = await db.Tenants.FirstAsync(t => t.Id == factory.TenantBId);
            tenantB.IsActive = true;
            await db.SaveChangesAsync();
        }
    }
}
