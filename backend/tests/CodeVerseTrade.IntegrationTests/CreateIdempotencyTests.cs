#pragma warning disable EF1002, EF1003 // SQL identifiers below are test-generated hex, never input.
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CodeVerseTrade.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CodeVerseTrade.IntegrationTests;

/// <summary>Duplicate protection for customer, supplier and product creation. Real SQL Server, throwaway database.</summary>
public sealed class CreateIdempotencyTests(TradeCoreWebFactory factory) : IClassFixture<TradeCoreWebFactory>
{
    private static string Unique() => Guid.NewGuid().ToString("N")[..12];

    private static object Body(string kind, string name) => kind switch
    {
        "customers" => new { name, city = "بغداد", iqdCreditLimit = 1000, usdCreditLimit = 10 },
        "suppliers" => new { name, contact = "x" },
        _ => new
        {
            sku = name, barcode = (string?)null, name, uom = "قطعة", iqdPrice = 1000, usdPrice = 1,
            reorderLevel = 0, initialUnitCost = 0, costCurrencyCode = "IQD",
        },
    };

    private static async Task<(HttpStatusCode Status, string Id)> PostAsync(
        (HttpClient Client, string Csrf) session, string kind, object body, string? key)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/{kind}") { Content = JsonContent.Create(body) };
        request.Headers.Add("X-CSRF-TOKEN", session.Csrf);
        if (key is not null) request.Headers.Add("Idempotency-Key", key);
        var response = await session.Client.SendAsync(request);
        if (!response.IsSuccessStatusCode) return (response.StatusCode, string.Empty);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (response.StatusCode, json.GetProperty("id").GetString()!);
    }

    private async Task<T> QueryAsync<T>(Func<AppDbContext, Task<T>> query)
    {
        using var scope = factory.Services.CreateScope();
        return await query(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    /// <summary>Rows for one name across all tenants, plus their dependent anchor rows.</summary>
    private Task<(int Parents, int Anchors)> CountAsync(string kind, string name) => QueryAsync(async db =>
    {
        switch (kind)
        {
            case "customers":
                var c = await db.Customers.IgnoreQueryFilters().Where(x => x.Name == name).Select(x => x.Id).ToListAsync();
                return (c.Count, await db.CustomerCurrencyBalances.IgnoreQueryFilters().CountAsync(x => c.Contains(x.CustomerId)));
            case "suppliers":
                var s = await db.Suppliers.IgnoreQueryFilters().Where(x => x.Name == name).Select(x => x.Id).ToListAsync();
                return (s.Count, await db.SupplierCurrencyBalances.IgnoreQueryFilters().CountAsync(x => s.Contains(x.SupplierId)));
            default:
                var p = await db.Products.IgnoreQueryFilters().Where(x => x.Name == name).Select(x => x.Id).ToListAsync();
                return (p.Count, await db.ProductCosts.IgnoreQueryFilters().CountAsync(x => p.Contains(x.ProductId)));
        }
    });

    private static int AnchorsPerParent(string kind) => kind == "products" ? 1 : 2;

    // Sign in once per user: the login endpoint is rate limited.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Task<(HttpClient, string)>> Sessions = new();

    private Task<(HttpClient, string)> SignInAsync(string email) =>
        Sessions.GetOrAdd(factory.DatabaseName + email, _ => factory.CreateAuthenticatedClientAsync(email));

    private Task<(HttpClient, string)> OwnerAAsync() => SignInAsync(TradeCoreWebFactory.TenantAOwnerEmail);

    [Theory]
    [InlineData("customers")]
    [InlineData("suppliers")]
    [InlineData("products")]
    public async Task SameKey_Replayed_ReturnsTheOriginalRecord(string kind)
    {
        var session = await OwnerAAsync();
        var (name, key) = (Unique(), Guid.NewGuid().ToString());

        var first = await PostAsync(session, kind, Body(kind, name), key);
        var second = await PostAsync(session, kind, Body(kind, name), key);

        Assert.Equal(HttpStatusCode.Created, first.Status);
        Assert.True((int)second.Status is 200 or 201, $"replay status {second.Status}");
        Assert.Equal(first.Id, second.Id);
        Assert.Equal((1, AnchorsPerParent(kind)), await CountAsync(kind, name));
    }

    [Theory]
    [InlineData("customers")]
    [InlineData("suppliers")]
    [InlineData("products")]
    public async Task SameKey_Concurrent_CreatesOneRecord(string kind)
    {
        var session = await OwnerAAsync();
        var (name, key) = (Unique(), Guid.NewGuid().ToString());

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => PostAsync(session, kind, Body(kind, name), key)));

        Assert.All(results, r => Assert.True((int)r.Status is 200 or 201, $"status {r.Status}"));
        Assert.Single(results.Select(r => r.Id).Distinct());
        Assert.Equal((1, AnchorsPerParent(kind)), await CountAsync(kind, name));
    }

    [Theory]
    [InlineData("customers")]
    [InlineData("suppliers")]
    [InlineData("products")]
    public async Task SameKey_DifferentPayload_IsConflict(string kind)
    {
        var session = await OwnerAAsync();
        var (name, other, key) = (Unique(), Unique(), Guid.NewGuid().ToString());

        await PostAsync(session, kind, Body(kind, name), key);
        var second = await PostAsync(session, kind, Body(kind, other), key);

        Assert.Equal(HttpStatusCode.Conflict, second.Status);
        Assert.Equal((0, 0), await CountAsync(kind, other));
    }

    [Theory]
    [InlineData("customers")]
    [InlineData("suppliers")]
    public async Task SameKey_DifferentPayloads_Concurrent_OnlyOneWins(string kind)
    {
        var session = await OwnerAAsync();
        var key = Guid.NewGuid().ToString();
        var names = Enumerable.Range(0, 6).Select(_ => Unique()).ToArray();

        var results = await Task.WhenAll(names.Select(n => PostAsync(session, kind, Body(kind, n), key)));

        Assert.Equal(1, results.Count(r => r.Status == HttpStatusCode.Created));
        Assert.Equal(5, results.Count(r => r.Status == HttpStatusCode.Conflict));
        var stored = 0;
        foreach (var n in names) stored += (await CountAsync(kind, n)).Parents;
        Assert.Equal(1, stored);
    }

    [Theory]
    [InlineData("customers")]
    [InlineData("suppliers")]
    [InlineData("products")]
    public async Task SameKey_AcrossTenants_StaysIsolated(string kind)
    {
        var a = await OwnerAAsync();
        var b = await SignInAsync(TradeCoreWebFactory.TenantBOwnerEmail);
        var (name, key) = (Unique(), Guid.NewGuid().ToString());

        var results = await Task.WhenAll(PostAsync(a, kind, Body(kind, name), key), PostAsync(b, kind, Body(kind, name), key));

        Assert.All(results, r => Assert.Equal(HttpStatusCode.Created, r.Status));
        Assert.NotEqual(results[0].Id, results[1].Id);
        Assert.Equal(2, (await CountAsync(kind, name)).Parents);
    }

    [Fact]
    public async Task SameSku_DifferentKeys_Concurrent_IsConflictNotServerError()
    {
        var session = await OwnerAAsync();
        var name = Unique();

        var results = await Task.WhenAll(Enumerable.Range(0, 8)
            .Select(_ => PostAsync(session, "products", Body("products", name), Guid.NewGuid().ToString())));

        Assert.Equal(1, results.Count(r => r.Status == HttpStatusCode.Created));
        Assert.Equal(7, results.Count(r => r.Status == HttpStatusCode.Conflict));
        Assert.Equal((1, 1), await CountAsync("products", name));
    }

    [Theory]
    [InlineData("customers")]
    [InlineData("suppliers")]
    public async Task IdenticalNames_WithDifferentKeys_AreBothCreated(string kind)
    {
        var session = await OwnerAAsync();
        var name = Unique();

        await PostAsync(session, kind, Body(kind, name), Guid.NewGuid().ToString());
        await PostAsync(session, kind, Body(kind, name), Guid.NewGuid().ToString());
        await PostAsync(session, kind, Body(kind, name), key: null);

        Assert.Equal((3, 6), await CountAsync(kind, name));
    }

    [Fact]
    public async Task OverlongKey_IsRejectedWithoutWriting()
    {
        var session = await OwnerAAsync();
        var name = Unique();

        var result = await PostAsync(session, "customers", Body("customers", name), new string('k', 129));

        Assert.Equal(HttpStatusCode.BadRequest, result.Status);
        Assert.Equal((0, 0), await CountAsync("customers", name));
    }

    /// <summary>
    /// A permanent database error after the business rows were written: nothing may remain,
    /// and it must not be retried. Sequence values survive rollback, so they count attempts.
    /// </summary>
    [Theory]
    [InlineData("customers")]
    [InlineData("suppliers")]
    [InlineData("products")]
    public async Task PermanentFailure_RollsBackEverything_AndIsNotRetried(string kind)
    {
        var session = await OwnerAAsync();
        var (name, key) = (Unique(), Guid.NewGuid().ToString());
        var suffix = Unique();
        await QueryAsync(async db =>
        {
            await db.Database.ExecuteSqlRawAsync($"CREATE SEQUENCE dbo.Attempts_{suffix} AS int START WITH 1");
            return await db.Database.ExecuteSqlRawAsync(
                $"CREATE TRIGGER dbo.Fail_{suffix} ON dbo.IdempotencyRecords AFTER INSERT AS " +
                $"BEGIN DECLARE @n int = NEXT VALUE FOR dbo.Attempts_{suffix}; THROW 50001, 'forced', 1; END");
        });

        try
        {
            try
            {
                var failed = await PostAsync(session, kind, Body(kind, name), key);
                Assert.Equal(HttpStatusCode.InternalServerError, failed.Status);
            }
            catch (Exception ex) when (ex is not Xunit.Sdk.XunitException)
            {
                // The test host may surface the unhandled server exception to the client.
            }

            Assert.Equal((0, 0), await CountAsync(kind, name));
            var attempts = await QueryAsync(db => db.Database
                .SqlQueryRaw<long>($"SELECT CAST(current_value AS bigint) AS Value FROM sys.sequences WHERE name = 'Attempts_{suffix}'")
                .ToListAsync());
            Assert.Equal(1, attempts.Single());
        }
        finally
        {
            await QueryAsync(db => db.Database.ExecuteSqlRawAsync($"DROP TRIGGER dbo.Fail_{suffix}"));
        }

        // The same key works once the fault is gone: no record of the failed attempt was kept.
        var retried = await PostAsync(session, kind, Body(kind, name), key);
        Assert.Equal(HttpStatusCode.Created, retried.Status);
    }
}
