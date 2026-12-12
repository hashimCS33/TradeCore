using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CodeVerseTrade.Application.Features.Products;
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

/// <summary>Regressions for the 2026-12-11 code review findings.</summary>
public sealed class ReviewFindingsRegressionTests(TradeCoreWebFactory factory) : IClassFixture<TradeCoreWebFactory>
{
    private const string ProblemJson = "application/problem+json";

    [Fact]
    public async Task SalesReturn_OfSoldOutArchivedProduct_ReactivatesItAndRestoresStock()
    {
        using var owner = await OwnerAsync();
        var (product, customer, supplier) = await CreatePartiesAndProductAsync(owner);
        await PurchaseAsync(owner, product, supplier, 5m);
        var sale = await SellAsync(owner, product, customer, 5m);
        Assert.Equal(HttpStatusCode.NoContent, await ArchiveProductAsync(owner, product));

        using var response = await PostRawAsync(owner, $"sales-invoices/{sale.Id}/return", null);

        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        // A product holding stock must never stay archived.
        Assert.False(await db.Products.IgnoreQueryFilters().Where(x => x.Id == product).Select(x => x.IsArchived).SingleAsync());
        Assert.Equal(5m, await db.StockBalances.IgnoreQueryFilters()
            .Where(x => x.ProductId == product && x.WarehouseId == factory.TenantAWh1Id).Select(x => x.Quantity).SingleAsync());
    }

    [Fact]
    public async Task DashboardTotals_DoNotNetOnePartysCreditAgainstAnothersDebt()
    {
        using var owner = await OwnerAsync();
        var before = await GetAsync(owner, "dashboard");

        // Debtor: 2 units unpaid = 200 IQD receivable, 8 units unpaid purchase = 80 IQD payable.
        var (product, debtor, creditorSupplier) = await CreatePartiesAndProductAsync(owner);
        await PurchaseAsync(owner, product, creditorSupplier, 8m);
        await SellAsync(owner, product, debtor, 2m);

        // A fully paid sale that is returned leaves that customer in credit (-100 IQD).
        var (_, creditCustomer, paidSupplier) = await CreatePartiesAndProductAsync(owner);
        var paidSale = await SellAsync(owner, product, creditCustomer, 1m, paid: 100m);
        using (var ret = await PostRawAsync(owner, $"sales-invoices/{paidSale.Id}/return", null))
            Assert.Equal(HttpStatusCode.OK, ret.StatusCode);

        // A fully paid purchase with a credit note leaves that supplier owing us (-30 IQD).
        var paidPurchase = await PurchaseAsync(owner, product, paidSupplier, 3m, paid: 30m);
        using (var note = await PostRawAsync(owner, $"purchase-invoices/{paidPurchase.Id}/return",
                   new { confirmedCreditNoteAmount = 30m, returnedLines = Array.Empty<object>() }))
            Assert.Equal(HttpStatusCode.OK, note.StatusCode);

        var after = await GetAsync(owner, "dashboard");
        Assert.Equal(200m, Total(after, "totalReceivablesIqd") - Total(before, "totalReceivablesIqd"));
        Assert.Equal(80m, Total(after, "totalPayablesIqd") - Total(before, "totalPayablesIqd"));

        static decimal Total(JsonElement dashboard, string name) => dashboard.GetProperty(name).GetDecimal();
    }

    [Fact]
    public async Task PurchaseList_ExposesLineQuantitiesAggregatedPerProduct()
    {
        using var owner = await OwnerAsync();
        var (product, _, supplier) = await CreatePartiesAndProductAsync(owner);
        var purchase = await PostAsync<PurchaseInvoiceDto>(owner, "purchase-invoices", new
        {
            supplierId = supplier, warehouseId = factory.TenantAWh1Id, currencyCode = CurrencyCode.IQD,
            invoiceExchangeRate = 1m, paidAmount = 0m,
            lines = new[]
            {
                new { productId = product, quantity = 4m, unitCost = 10m },
                new { productId = product, quantity = 3m, unitCost = 10m }
            }
        });

        var page = await GetAsync(owner, "purchase-invoices?pageSize=100");
        var row = page.GetProperty("items").EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == purchase.Id);

        Assert.True(row.TryGetProperty("lines", out var lines), "Purchase summary has no lines.");
        var line = Assert.Single(lines.EnumerateArray().ToList());
        Assert.Equal(product, line.GetProperty("productId").GetGuid());
        Assert.Equal(7m, line.GetProperty("quantity").GetDecimal());
    }

    [Theory]
    [InlineData("""{"confirmedCreditNoteAmount":10,"returnedLines":[null]}""")]
    [InlineData("""{"confirmedCreditNoteAmount":10,"returnedLines":[null,null]}""")]
    public async Task PurchaseReturn_WithNullReturnedLine_IsABadRequestNotAServerError(string json)
    {
        using var owner = await OwnerAsync();
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/purchase-invoices/{Guid.NewGuid()}/return");
        request.Headers.Add("X-CSRF-TOKEN", owner.Csrf);
        request.Headers.Add("Idempotency-Key", NewKey());
        request.Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");

        using var response = await owner.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task RateLimitRejection_IsSentAsProblemJson()
    {
        using var limited = factory.WithWebHostBuilder(b => b.UseSetting("RateLimiting:LoginPermitLimit", "1"));
        var client = limited.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var credentials = new { email = "nobody@tradecore.test", password = "Wrong!Password1" };
        using var first = await client.PostAsJsonAsync("/api/v1/auth/login", credentials);

        using var second = await client.PostAsJsonAsync("/api/v1/auth/login", credentials);

        Assert.Equal(HttpStatusCode.TooManyRequests, second.StatusCode);
        Assert.Equal(ProblemJson, second.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task UnauthenticatedAndForbiddenResponses_AreSentAsProblemJson()
    {
        using var anonymous = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var unauthorized = await anonymous.GetAsync("/api/v1/dashboard");
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
        Assert.Equal(ProblemJson, unauthorized.Content.Headers.ContentType?.MediaType);

        var (clerk, csrf) = await factory.CreateAuthenticatedClientAsync(TradeCoreWebFactory.TenantAClerkEmail);
        using var _ = clerk;
        using var forbidden = await TradeCoreWebFactory.PostAuthorizedAsync(clerk, csrf,
            $"/api/v1/purchase-invoices/{Guid.NewGuid()}/return", null, NewKey());
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal(ProblemJson, forbidden.Content.Headers.ContentType?.MediaType);
    }

    private sealed record Session(HttpClient Client, string Csrf) : IDisposable
    {
        public void Dispose() => Client.Dispose();
    }

    private async Task<Session> OwnerAsync()
    {
        var (client, csrf) = await factory.CreateAuthenticatedClientAsync(TradeCoreWebFactory.TenantAOwnerEmail);
        return new Session(client, csrf);
    }

    private static string NewKey() => Guid.NewGuid().ToString("N");

    private static Task<HttpResponseMessage> PostRawAsync(Session s, string path, object? body) =>
        TradeCoreWebFactory.PostAuthorizedAsync(s.Client, s.Csrf, $"/api/v1/{path}", body, NewKey());

    private static async Task<T> PostAsync<T>(Session s, string path, object body)
    {
        using var response = await PostRawAsync(s, path, body);
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{path}: {response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(TradeCoreWebFactory.JsonOptions))!;
    }

    private static Task<JsonElement> GetAsync(Session s, string path) =>
        s.Client.GetFromJsonAsync<JsonElement>($"/api/v1/{path}");

    private static async Task<(Guid Product, Guid Customer, Guid Supplier)> CreatePartiesAndProductAsync(Session s)
    {
        var suffix = NewKey()[..12];
        var product = await PostAsync<ProductDto>(s, "products",
            new CreateProductCommand($"RF-{suffix}", null, $"RF product {suffix}", "box", 100m, 1m, 0m, CurrencyCode.IQD));
        var customer = await PostAsync<JsonElement>(s, "customers",
            new { name = $"RF customer {suffix}", city = "Baghdad", iqdCreditLimit = 100000m, usdCreditLimit = 10000m });
        var supplier = await PostAsync<JsonElement>(s, "suppliers", new { name = $"RF supplier {suffix}", contact = "test" });
        return (product.Id, customer.GetProperty("id").GetGuid(), supplier.GetProperty("id").GetGuid());
    }

    private Task<PurchaseInvoiceDto> PurchaseAsync(Session s, Guid product, Guid supplier, decimal quantity, decimal paid = 0m) =>
        PostAsync<PurchaseInvoiceDto>(s, "purchase-invoices", new
        {
            supplierId = supplier, warehouseId = factory.TenantAWh1Id, currencyCode = CurrencyCode.IQD,
            invoiceExchangeRate = 1m, paidAmount = paid,
            lines = new[] { new { productId = product, quantity, unitCost = 10m } }
        });

    private Task<SalesInvoiceDto> SellAsync(Session s, Guid product, Guid customer, decimal quantity, decimal paid = 0m) =>
        PostAsync<SalesInvoiceDto>(s, "sales-invoices", new
        {
            customerId = customer, warehouseId = factory.TenantAWh1Id, currencyCode = CurrencyCode.IQD, paidAmount = paid,
            lines = new[] { new SalesLineRequest(product, quantity) }
        });

    private static async Task<HttpStatusCode> ArchiveProductAsync(Session s, Guid product)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, $"/api/v1/products/{product}");
        request.Headers.Add("X-CSRF-TOKEN", s.Csrf);
        using var response = await s.Client.SendAsync(request);
        return response.StatusCode;
    }
}
