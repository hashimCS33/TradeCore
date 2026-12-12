using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CodeVerseTrade.Application.Abstractions;
using CodeVerseTrade.Application.Features.Dashboard;
using CodeVerseTrade.Domain.Entities;
using CodeVerseTrade.Domain.Enums;
using CodeVerseTrade.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CodeVerseTrade.IntegrationTests;

public sealed class WeeklySalesDashboardTests(TradeCoreWebFactory factory) : IClassFixture<TradeCoreWebFactory>
{
    private static readonly DateTime WeekStartUtc = new(2026, 12, 4, 21, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task Dashboard_UsesIraqCalendarDaysAndAllTenantInvoices_RegardlessOfInvoicePage()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var customerA = AddCustomer(db, factory.TenantAId);
        var customerB = AddCustomer(db, factory.TenantBId);
        db.SalesInvoices.AddRange(
            Sale(customerA, factory.TenantAWh1Id, factory.TenantAOwnerId, WeekStartUtc.AddTicks(-1), CurrencyCode.IQD, 9000),
            Sale(customerA, factory.TenantAWh1Id, factory.TenantAOwnerId, WeekStartUtc, CurrencyCode.IQD, 1000),
            Sale(customerA, factory.TenantAWh1Id, factory.TenantAOwnerId, WeekStartUtc.AddHours(23), CurrencyCode.IQD, 2000),
            Sale(customerA, factory.TenantAWh1Id, factory.TenantAOwnerId, WeekStartUtc.AddHours(5), CurrencyCode.USD, 12.34m),
            Sale(customerA, factory.TenantAWh1Id, factory.TenantAOwnerId, WeekStartUtc.AddDays(1), CurrencyCode.IQD, 4000),
            Sale(customerA, factory.TenantAWh1Id, factory.TenantAOwnerId, WeekStartUtc.AddDays(1), CurrencyCode.USD, 5.67m),
            Sale(customerA, factory.TenantAWh1Id, factory.TenantAOwnerId, WeekStartUtc.AddDays(1), CurrencyCode.USD, 100m, returned: true),
            Sale(customerA, factory.TenantAWh1Id, factory.TenantAOwnerId, WeekStartUtc.AddDays(7).AddTicks(-1), CurrencyCode.USD, 42m),
            Sale(customerA, factory.TenantAWh1Id, factory.TenantAOwnerId, WeekStartUtc.AddDays(7), CurrencyCode.IQD, 8000),
            Sale(customerB, factory.TenantBWh1Id, factory.TenantBOwnerId, WeekStartUtc, CurrencyCode.IQD, 50000));
        await db.SaveChangesAsync();

        using var app = AtFixedWeek();
        using var client = await SignInAsync(app, TradeCoreWebFactory.TenantAOwnerEmail);

        var firstPage = await client.GetFromJsonAsync<JsonElement>("/api/v1/sales-invoices?page=1&pageSize=1");
        var firstDashboard = await ReadDashboardAsync(client);
        var secondPage = await client.GetFromJsonAsync<JsonElement>("/api/v1/sales-invoices?page=2&pageSize=1");
        var secondDashboard = await ReadDashboardAsync(client);

        Assert.Equal(9, firstPage.GetProperty("totalCount").GetInt32());
        Assert.NotEqual(
            Assert.Single(firstPage.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid(),
            Assert.Single(secondPage.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());
        Assert.Equal(firstDashboard.WeeklySales.ToArray(), secondDashboard.WeeklySales.ToArray());
        Assert.Equal(
            new DailySalesDto[]
            {
                new(new DateOnly(2026, 12, 5), 3000m, 12.34m),
                new(new DateOnly(2026, 12, 6), 4000m, 5.67m),
                new(new DateOnly(2026, 12, 7), 0m, 0m),
                new(new DateOnly(2026, 12, 8), 0m, 0m),
                new(new DateOnly(2026, 12, 9), 0m, 0m),
                new(new DateOnly(2026, 12, 10), 0m, 0m),
                new(new DateOnly(2026, 12, 11), 0m, 42m)
            },
            firstDashboard.WeeklySales.ToArray());
    }

    [Fact]
    public async Task Dashboard_EmptyTenantReturnsSevenZeroDays_AndRejectsAnonymousRequest()
    {
        using var app = AtFixedWeek();
        using var anonymous = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var denied = await anonymous.GetAsync("/api/v1/dashboard");
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);

        using var nextWeekApp = AtFixedWeek(WeekStartUtc.AddDays(8));
        using var client = await SignInAsync(nextWeekApp, TradeCoreWebFactory.TenantBOwnerEmail);
        var dashboard = await ReadDashboardAsync(client);

        Assert.Equal(7, dashboard.WeeklySales.Count);
        Assert.Equal(new DateOnly(2026, 12, 12), dashboard.WeeklySales[0].Date);
        Assert.All(dashboard.WeeklySales, day => Assert.Equal((0m, 0m), (day.TotalIqd, day.TotalUsd)));
    }

    private WebApplicationFactory<Program> AtFixedWeek(DateTime? now = null) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddSingleton<ITimeProvider>(new FixedClock(now ?? WeekStartUtc.AddDays(7).AddTicks(-1)))));

    private static async Task<HttpClient> SignInAsync(WebApplicationFactory<Program> app, string email)
    {
        var client = app.CreateClient();
        using var response = await client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email,
            password = TradeCoreWebFactory.TestPassword
        });
        response.EnsureSuccessStatusCode();
        return client;
    }

    private static async Task<DashboardSummaryDto> ReadDashboardAsync(HttpClient client)
    {
        var dashboard = await client.GetFromJsonAsync<DashboardSummaryDto>("/api/v1/dashboard", TradeCoreWebFactory.JsonOptions);
        return Assert.IsType<DashboardSummaryDto>(dashboard);
    }

    private static Customer AddCustomer(AppDbContext db, Guid tenantId)
    {
        var customer = new Customer
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Name = "Weekly chart test customer",
            IsActive = true,
            CreatedAtUtc = WeekStartUtc
        };
        db.Customers.Add(customer);
        return customer;
    }

    private static SalesInvoice Sale(
        Customer customer, Guid warehouseId, Guid userId, DateTime createdAtUtc,
        CurrencyCode currency, decimal total, bool returned = false)
    {
        var id = Guid.NewGuid();
        return new SalesInvoice
        {
            Id = id,
            TenantId = customer.TenantId,
            CustomerId = customer.Id,
            WarehouseId = warehouseId,
            CreatedByUserId = userId,
            CreatedAtUtc = createdAtUtc,
            CurrencyCode = currency,
            TotalAmount = total,
            PaidAmount = total,
            InvoiceNumber = $"W-{id:N}",
            IdempotencyKey = id.ToString(),
            IsReturned = returned
        };
    }

    private sealed class FixedClock(DateTime now) : ITimeProvider
    {
        public DateTime UtcNow => now;
    }
}
