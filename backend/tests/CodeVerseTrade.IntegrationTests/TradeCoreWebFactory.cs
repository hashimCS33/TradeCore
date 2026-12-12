using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using CodeVerseTrade.Domain.Entities;
using CodeVerseTrade.Domain.Enums;
using CodeVerseTrade.Infrastructure.Data;
using CodeVerseTrade.Infrastructure.Identity;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CodeVerseTrade.IntegrationTests;

public sealed class TradeCoreWebFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public string DatabaseName { get; } = $"CodeVerseTrade_Test_{Guid.NewGuid():N}";
    public string ConnectionString =>
        $"Server=(localdb)\\MSSQLLocalDB;Database={DatabaseName};Trusted_Connection=True;TrustServerCertificate=True;MultipleActiveResultSets=True";

    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    // Tenant A (Primary)
    public Guid TenantAId { get; } = Guid.NewGuid();
    public Guid TenantAWh1Id { get; } = Guid.NewGuid();
    public Guid TenantAWh2Id { get; } = Guid.NewGuid();
    public Guid TenantAOwnerId { get; private set; }
    public Guid TenantAClerkId { get; private set; }
    public Guid TenantAManagerId { get; private set; }

    // Tenant B (Isolation peer)
    public Guid TenantBId { get; } = Guid.NewGuid();
    public Guid TenantBWh1Id { get; } = Guid.NewGuid();
    public Guid TenantBOwnerId { get; private set; }

    // TEST-ONLY credentials
    public const string TestPassword = "TradeCore!Test123";
    public const string TenantAOwnerEmail = "owner-a@tradecore.test";
    public const string TenantAClerkEmail = "clerk-a@tradecore.test";
    public const string TenantAManagerEmail = "manager-a@tradecore.test";
    public const string TenantBOwnerEmail = "owner-b@tradecore.test";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:DefaultConnection", ConnectionString);
        builder.UseSetting("AutoSeedDemoData", "false");
    }

    public async Task InitializeAsync()
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.MigrateAsync();

        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        await DevDataSeeder.SeedRolesAsync(roleManager);

        var now = DateTime.UtcNow;
        db.Tenants.AddRange(
            new Tenant { Id = TenantAId, Name = "شركة الرافدين - اختبار أ", IsActive = true, CreatedAtUtc = now },
            new Tenant { Id = TenantBId, Name = "شركة دجلة - اختبار ب", IsActive = true, CreatedAtUtc = now });

        db.Warehouses.AddRange(
            new Warehouse { Id = TenantAWh1Id, TenantId = TenantAId, Name = "مخزن الشورجة", Location = "بغداد", IsActive = true, CreatedAtUtc = now },
            new Warehouse { Id = TenantAWh2Id, TenantId = TenantAId, Name = "مخزن جميلة", Location = "بغداد", IsActive = true, CreatedAtUtc = now },
            new Warehouse { Id = TenantBWh1Id, TenantId = TenantBId, Name = "مخزن البصرة", Location = "البصرة", IsActive = true, CreatedAtUtc = now });

        await db.SaveChangesAsync();

        TenantAOwnerId = await CreateUserAsync(userManager, TenantAId, TenantAOwnerEmail, "Owner A", TradeRoles.Owner);
        TenantAClerkId = await CreateUserAsync(userManager, TenantAId, TenantAClerkEmail, "Clerk A", TradeRoles.SalesClerk);
        TenantAManagerId = await CreateUserAsync(userManager, TenantAId, TenantAManagerEmail, "Manager A", TradeRoles.WarehouseManager);
        TenantBOwnerId = await CreateUserAsync(userManager, TenantBId, TenantBOwnerEmail, "Owner B", TradeRoles.Owner);
    }

    private static async Task<Guid> CreateUserAsync(
        UserManager<ApplicationUser> userManager,
        Guid tenantId,
        string email,
        string fullName,
        string role)
    {
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            FullName = fullName,
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };
        var res = await userManager.CreateAsync(user, TestPassword);
        if (!res.Succeeded)
            throw new InvalidOperationException($"Failed to seed user {email}: {string.Join(", ", res.Errors.Select(e => e.Description))}");
        await userManager.AddToRoleAsync(user, role);
        return user.Id;
    }

    public async Task<(HttpClient Client, string CsrfToken)> CreateAuthenticatedClientAsync(string email, string password = TestPassword)
    {
        var client = CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });

        var loginResp = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password });
        if (loginResp.StatusCode != HttpStatusCode.OK)
        {
            var body = await loginResp.Content.ReadAsStringAsync();
            throw new InvalidOperationException($"Login failed for {email} ({loginResp.StatusCode}): {body}");
        }

        var json = await loginResp.Content.ReadFromJsonAsync<JsonElement>();
        var csrf = json.GetProperty("csrfToken").GetString()!;
        return (client, csrf);
    }

    public static async Task<HttpResponseMessage> PostAuthorizedAsync(
        HttpClient client,
        string csrfToken,
        string url,
        object? body,
        string? idempotencyKey = null)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, url);
        req.Headers.Add("X-CSRF-TOKEN", csrfToken);
        if (!string.IsNullOrWhiteSpace(idempotencyKey))
            req.Headers.Add("Idempotency-Key", idempotencyKey);
        if (body is not null)
            req.Content = JsonContent.Create(body, options: JsonOptions);
        return await client.SendAsync(req);
    }

    public new async Task DisposeAsync()
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureDeletedAsync();
        await base.DisposeAsync();
    }
}
