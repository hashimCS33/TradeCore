using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CodeVerseTrade.Application.Features.Customers;
using CodeVerseTrade.Application.Features.Products.CreateProduct;
using CodeVerseTrade.Application.Features.Sales.CreateSalesInvoice;
using CodeVerseTrade.Domain.Enums;
using CodeVerseTrade.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CodeVerseTrade.IntegrationTests;

public sealed class ConcurrencyAndIdempotencyTests(TradeCoreWebFactory factory)
    : IClassFixture<TradeCoreWebFactory>
{
    private async Task<(Guid ProductId, Guid CustomerId)> SeedProductWithStockAsync(
        HttpClient owner,
        string csrf,
        decimal wh1Qty,
        decimal wh2Qty = 0m)
    {
        var pResp = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/products",
            new CreateProductCommand($"CNC-{Guid.NewGuid():N}"[..10], null, "صنف اختبار تزامن", "كرتون", 10000m, 8m, 2m, CurrencyCode.IQD));
        var prod = (await pResp.Content.ReadFromJsonAsync<ProductDto>(TradeCoreWebFactory.JsonOptions))!;

        var sResp = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/suppliers",
            new { name = $"مورد تزامن {Guid.NewGuid():N}"[..18], contact = "07700000001" });
        var supId = (await sResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var cResp = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/customers",
            new CreateCustomerCommand($"عميل تزامن {Guid.NewGuid():N}"[..18], "بغداد", 9999999m, 9999m));
        var cust = (await cResp.Content.ReadFromJsonAsync<CustomerDto>(TradeCoreWebFactory.JsonOptions))!;

        if (wh1Qty > 0m)
        {
            var r1 = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/purchase-invoices",
                new
                {
                    supplierId = supId,
                    warehouseId = factory.TenantAWh1Id,
                    currencyCode = CurrencyCode.IQD,
                    invoiceExchangeRate = 1m,
                    paidAmount = 0m,
                    lines = new[] { new { productId = prod.Id, quantity = wh1Qty, unitCost = 7000m } }
                },
                $"cnc-p1-{Guid.NewGuid():N}");
            Assert.Equal(HttpStatusCode.Created, r1.StatusCode);
        }

        if (wh2Qty > 0m)
        {
            var r2 = await TradeCoreWebFactory.PostAuthorizedAsync(owner, csrf, "/api/v1/purchase-invoices",
                new
                {
                    supplierId = supId,
                    warehouseId = factory.TenantAWh2Id,
                    currencyCode = CurrencyCode.IQD,
                    invoiceExchangeRate = 1m,
                    paidAmount = 0m,
                    lines = new[] { new { productId = prod.Id, quantity = wh2Qty, unitCost = 7000m } }
                },
                $"cnc-p2-{Guid.NewGuid():N}");
            Assert.Equal(HttpStatusCode.Created, r2.StatusCode);
        }

        return (prod.Id, cust.Id);
    }

    [Fact]
    public async Task ParallelSameIdempotencyKey_CreatesExactlyOneInvoice_AndRejectsPayloadMismatchWith409()
    {
        var (owner1, csrf1) = await factory.CreateAuthenticatedClientAsync(TradeCoreWebFactory.TenantAOwnerEmail);
        var (owner2, csrf2) = await factory.CreateAuthenticatedClientAsync(TradeCoreWebFactory.TenantAOwnerEmail);
        var (productId, customerId) = await SeedProductWithStockAsync(owner1, csrf1, wh1Qty: 20m);

        var sharedKey = $"idem-race-{Guid.NewGuid():N}";
        var payload = new
        {
            customerId,
            warehouseId = factory.TenantAWh1Id,
            currencyCode = CurrencyCode.IQD,
            paidAmount = 0m,
            creditOverrideRequested = false,
            lines = new[] { new SalesLineRequest(productId, 5m) }
        };

        // Fire 2 parallel identical requests with the SAME Idempotency-Key
        var t1 = TradeCoreWebFactory.PostAuthorizedAsync(owner1, csrf1, "/api/v1/sales-invoices", payload, sharedKey);
        var t2 = TradeCoreWebFactory.PostAuthorizedAsync(owner2, csrf2, "/api/v1/sales-invoices", payload, sharedKey);
        var responses = await Task.WhenAll(t1, t2);

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
        var dto1 = (await responses[0].Content.ReadFromJsonAsync<SalesInvoiceDto>(TradeCoreWebFactory.JsonOptions))!;
        var dto2 = (await responses[1].Content.ReadFromJsonAsync<SalesInvoiceDto>(TradeCoreWebFactory.JsonOptions))!;
        Assert.Equal(dto1.Id, dto2.Id);

        // Stock must be deducted ONCE: 20 - 5 = 15
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var bal = await db.StockBalances.IgnoreQueryFilters()
                .FirstAsync(b => b.TenantId == factory.TenantAId && b.ProductId == productId && b.WarehouseId == factory.TenantAWh1Id);
            Assert.Equal(15m, bal.Quantity);
        }

        // Reusing same Idempotency-Key with DIFFERENT payload => 409 Conflict
        var mismatchPayload = new
        {
            customerId,
            warehouseId = factory.TenantAWh1Id,
            currencyCode = CurrencyCode.IQD,
            paidAmount = 0m,
            creditOverrideRequested = false,
            lines = new[] { new SalesLineRequest(productId, 6m) }
        };
        var mismatchResp = await TradeCoreWebFactory.PostAuthorizedAsync(owner1, csrf1, "/api/v1/sales-invoices", mismatchPayload, sharedKey);
        Assert.Equal(HttpStatusCode.Conflict, mismatchResp.StatusCode);
    }

    [Fact]
    public async Task ParallelStockDepletionRace_ExactlyOneSucceeds_StockNeverGoesNegative()
    {
        var (owner1, csrf1) = await factory.CreateAuthenticatedClientAsync(TradeCoreWebFactory.TenantAOwnerEmail);
        var (owner2, csrf2) = await factory.CreateAuthenticatedClientAsync(TradeCoreWebFactory.TenantAOwnerEmail);
        var (productId, customerId) = await SeedProductWithStockAsync(owner1, csrf1, wh1Qty: 10m);

        var body = new
        {
            customerId,
            warehouseId = factory.TenantAWh1Id,
            currencyCode = CurrencyCode.IQD,
            paidAmount = 0m,
            creditOverrideRequested = false,
            lines = new[] { new SalesLineRequest(productId, 7m) }
        };

        var t1 = TradeCoreWebFactory.PostAuthorizedAsync(owner1, csrf1, "/api/v1/sales-invoices", body, $"race-a-{Guid.NewGuid():N}");
        var t2 = TradeCoreWebFactory.PostAuthorizedAsync(owner2, csrf2, "/api/v1/sales-invoices", body, $"race-b-{Guid.NewGuid():N}");
        var responses = await Task.WhenAll(t1, t2);

        var codes = responses.Select(r => r.StatusCode).OrderBy(c => c).ToList();
        Assert.Contains(HttpStatusCode.Created, codes);
        Assert.Contains(HttpStatusCode.Conflict, codes);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var bal = await db.StockBalances.IgnoreQueryFilters()
            .FirstAsync(b => b.TenantId == factory.TenantAId && b.ProductId == productId && b.WarehouseId == factory.TenantAWh1Id);
        Assert.Equal(3m, bal.Quantity);
    }

    [Fact]
    public async Task ParallelOppositeDirectionTransfers_CompleteWithoutDeadlock_AndPreserveTotalStock()
    {
        var (owner1, csrf1) = await factory.CreateAuthenticatedClientAsync(TradeCoreWebFactory.TenantAOwnerEmail);
        var (owner2, csrf2) = await factory.CreateAuthenticatedClientAsync(TradeCoreWebFactory.TenantAOwnerEmail);
        var (productId, _) = await SeedProductWithStockAsync(owner1, csrf1, wh1Qty: 15m, wh2Qty: 15m);

        var t1 = TradeCoreWebFactory.PostAuthorizedAsync(owner1, csrf1, "/api/v1/inventory/transfers",
            new { productId, fromWarehouseId = factory.TenantAWh1Id, toWarehouseId = factory.TenantAWh2Id, quantity = 5m },
            $"opp-1-{Guid.NewGuid():N}");
        var t2 = TradeCoreWebFactory.PostAuthorizedAsync(owner2, csrf2, "/api/v1/inventory/transfers",
            new { productId, fromWarehouseId = factory.TenantAWh2Id, toWarehouseId = factory.TenantAWh1Id, quantity = 4m },
            $"opp-2-{Guid.NewGuid():N}");

        var responses = await Task.WhenAll(t1, t2);
        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var balances = await db.StockBalances.IgnoreQueryFilters()
            .Where(b => b.TenantId == factory.TenantAId && b.ProductId == productId)
            .ToListAsync();

        var wh1 = balances.First(b => b.WarehouseId == factory.TenantAWh1Id).Quantity;
        var wh2 = balances.First(b => b.WarehouseId == factory.TenantAWh2Id).Quantity;
        Assert.Equal(14m, wh1); // 15 - 5 + 4
        Assert.Equal(16m, wh2); // 15 + 5 - 4
        Assert.Equal(30m, wh1 + wh2);
    }
}
