using CodeVerseTrade.Domain.Entities;
using CodeVerseTrade.Domain.Enums;
using CodeVerseTrade.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace CodeVerseTrade.Infrastructure.Data;

/// <summary>
/// Idempotent development/test seeder.
/// All credentials are TEST-ONLY with environment-variable overrides.
/// </summary>
public static class DevDataSeeder
{
    public static readonly Guid DemoTenantId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    public static readonly Guid MainWarehouseId = Guid.Parse("22222222-2222-2222-2222-222222222221");
    public static readonly Guid SecondaryWarehouseId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    public static readonly Guid ThirdWarehouseId = Guid.Parse("22222222-2222-2222-2222-222222222223");

    public static async Task SeedRolesAsync(RoleManager<IdentityRole<Guid>> roleManager)
    {
        string[] allRoles = [TradeRoles.Owner, TradeRoles.WarehouseManager, TradeRoles.SalesClerk, TradeRoles.PlatformAdmin];
        foreach (var roleName in allRoles)
        {
            if (!await roleManager.RoleExistsAsync(roleName))
                await roleManager.CreateAsync(new IdentityRole<Guid>(roleName));
        }
    }

    public static async Task SeedDemoTenantAsync(
        AppDbContext db,
        UserManager<ApplicationUser> userManager,
        RoleManager<IdentityRole<Guid>> roleManager)
    {
        await SeedRolesAsync(roleManager);

        if (await db.Tenants.AnyAsync(t => t.Id == DemoTenantId))
            return;

        var now = DateTime.UtcNow;
        db.Tenants.Add(new Tenant
        {
            Id = DemoTenantId,
            Name = "مجموعة الرافدين لتجارة الجملة",
            IsActive = true,
            CreatedAtUtc = now
        });

        db.Warehouses.AddRange(
            new Warehouse
            {
                Id = MainWarehouseId,
                TenantId = DemoTenantId,
                Name = "مخزن جميلة المركزي",
                Location = "بغداد - جميلة",
                IsActive = true,
                CreatedAtUtc = now
            },
            new Warehouse
            {
                Id = SecondaryWarehouseId,
                TenantId = DemoTenantId,
                Name = "مخزن الشورجة الرئيسي",
                Location = "بغداد - الشورجة",
                IsActive = true,
                CreatedAtUtc = now
            },
            new Warehouse
            {
                Id = ThirdWarehouseId,
                TenantId = DemoTenantId,
                Name = "مخزن الكرادة",
                Location = "بغداد - الكرادة",
                IsActive = true,
                CreatedAtUtc = now
            });

        await db.SaveChangesAsync();

        // TEST-ONLY local credentials with env overrides
        var ownerEmail = Environment.GetEnvironmentVariable("TRADECORE_SEED_OWNER_EMAIL") ?? "owner@tradecore.local";
        var ownerPass = Environment.GetEnvironmentVariable("TRADECORE_SEED_OWNER_PASSWORD") ?? "TradeCore!Test123";
        var clerkEmail = Environment.GetEnvironmentVariable("TRADECORE_SEED_CLERK_EMAIL") ?? "clerk@tradecore.local";
        var clerkPass = Environment.GetEnvironmentVariable("TRADECORE_SEED_CLERK_PASSWORD") ?? "TradeCore!Test123";

        var owner = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            TenantId = DemoTenantId,
            UserName = ownerEmail,
            Email = ownerEmail,
            EmailConfirmed = true,
            FullName = "حيدر الجبوري",
            IsActive = true,
            CreatedAtUtc = now
        };
        if ((await userManager.CreateAsync(owner, ownerPass)).Succeeded)
            await userManager.AddToRoleAsync(owner, TradeRoles.Owner);

        var clerk = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            TenantId = DemoTenantId,
            UserName = clerkEmail,
            Email = clerkEmail,
            EmailConfirmed = true,
            FullName = "أحمد الكعبي",
            IsActive = true,
            CreatedAtUtc = now
        };
        if ((await userManager.CreateAsync(clerk, clerkPass)).Succeeded)
            await userManager.AddToRoleAsync(clerk, TradeRoles.SalesClerk);

        // Seed 3 Iraqi wholesale products with balanced initial stock + MWAC
        var p1Id = Guid.Parse("33333333-3333-3333-3333-333333333331");
        var p2Id = Guid.Parse("33333333-3333-3333-3333-333333333332");
        var p3Id = Guid.Parse("33333333-3333-3333-3333-333333333333");

        db.Products.AddRange(
            new Product
            {
                Id = p1Id, TenantId = DemoTenantId, Sku = "OIL-5L", Barcode = "6281004000101",
                Name = "زيت طبخ نباتي 5 لتر", Uom = "كرتون (4×5 لتر)",
                IqdPrice = 82000m, UsdPrice = 55m, ReorderLevel = 15m, CreatedAtUtc = now
            },
            new Product
            {
                Id = p2Id, TenantId = DemoTenantId, Sku = "TEA-CEY", Barcode = "6281004000102",
                Name = "شاي سيلاني فاخر 500 غم", Uom = "كرتون (24 علبة)",
                IqdPrice = 96000m, UsdPrice = 64m, ReorderLevel = 10m, CreatedAtUtc = now
            },
            new Product
            {
                Id = p3Id, TenantId = DemoTenantId, Sku = "SUG-50K", Barcode = "6281004000103",
                Name = "سكر أبيض برازيلي 50 كغم", Uom = "كيس (50 كغم)",
                IqdPrice = 62000m, UsdPrice = 42m, ReorderLevel = 20m, CreatedAtUtc = now
            });

        db.ProductCosts.AddRange(
            new ProductCost { Id = Guid.NewGuid(), TenantId = DemoTenantId, ProductId = p1Id, CostCurrencyCode = CurrencyCode.IQD, AverageUnitCost = 71500m, UpdatedAtUtc = now },
            new ProductCost { Id = Guid.NewGuid(), TenantId = DemoTenantId, ProductId = p2Id, CostCurrencyCode = CurrencyCode.IQD, AverageUnitCost = 84000m, UpdatedAtUtc = now },
            new ProductCost { Id = Guid.NewGuid(), TenantId = DemoTenantId, ProductId = p3Id, CostCurrencyCode = CurrencyCode.IQD, AverageUnitCost = 54000m, UpdatedAtUtc = now });

        void AddInitialStock(Guid prodId, Guid whId, decimal qty, decimal cost, string refNum)
        {
            db.StockBalances.Add(new StockBalance
            {
                Id = Guid.NewGuid(), TenantId = DemoTenantId, ProductId = prodId, WarehouseId = whId, Quantity = qty, UpdatedAtUtc = now
            });
            db.StockMovements.Add(new StockMovement
            {
                Id = Guid.NewGuid(), TenantId = DemoTenantId, ProductId = prodId, WarehouseId = whId,
                Type = MovementType.PurchaseIn, Quantity = qty, UnitCostSnapshot = cost,
                ReferenceNumber = refNum, CreatedByUserId = owner.Id, CreatedAtUtc = now
            });
        }

        AddInitialStock(p1Id, MainWarehouseId, 60m, 71500m, "OPEN-001");
        AddInitialStock(p1Id, SecondaryWarehouseId, 35m, 71500m, "OPEN-002");
        AddInitialStock(p2Id, MainWarehouseId, 40m, 84000m, "OPEN-003");
        AddInitialStock(p2Id, ThirdWarehouseId, 20m, 84000m, "OPEN-004");
        AddInitialStock(p3Id, MainWarehouseId, 80m, 54000m, "OPEN-005");

        // Seed 2 Customers + anchor balances
        var c1Id = Guid.Parse("44444444-4444-4444-4444-444444444441");
        var c2Id = Guid.Parse("44444444-4444-4444-4444-444444444442");

        db.Customers.AddRange(
            new Customer { Id = c1Id, TenantId = DemoTenantId, Name = "أسواق المنصور للجملة", City = "بغداد", IqdCreditLimit = 10000000m, UsdCreditLimit = 8000m, IsActive = true, CreatedAtUtc = now },
            new Customer { Id = c2Id, TenantId = DemoTenantId, Name = "شركة النور التجارية", City = "البصرة", IqdCreditLimit = 500000m, UsdCreditLimit = 1000m, IsActive = true, CreatedAtUtc = now });

        db.CustomerCurrencyBalances.AddRange(
            new CustomerCurrencyBalance { Id = Guid.NewGuid(), TenantId = DemoTenantId, CustomerId = c1Id, CurrencyCode = CurrencyCode.IQD, Balance = 0m, UpdatedAtUtc = now },
            new CustomerCurrencyBalance { Id = Guid.NewGuid(), TenantId = DemoTenantId, CustomerId = c1Id, CurrencyCode = CurrencyCode.USD, Balance = 0m, UpdatedAtUtc = now },
            new CustomerCurrencyBalance { Id = Guid.NewGuid(), TenantId = DemoTenantId, CustomerId = c2Id, CurrencyCode = CurrencyCode.IQD, Balance = 0m, UpdatedAtUtc = now },
            new CustomerCurrencyBalance { Id = Guid.NewGuid(), TenantId = DemoTenantId, CustomerId = c2Id, CurrencyCode = CurrencyCode.USD, Balance = 0m, UpdatedAtUtc = now });

        // Seed 2 Suppliers + anchor balances
        var s1Id = Guid.Parse("55555555-5555-5555-5555-555555555551");
        var s2Id = Guid.Parse("55555555-5555-5555-5555-555555555552");

        db.Suppliers.AddRange(
            new Supplier { Id = s1Id, TenantId = DemoTenantId, Name = "شركة الرافدين للاستيراد", Contact = "0770-111-2233", IsActive = true, CreatedAtUtc = now },
            new Supplier { Id = s2Id, TenantId = DemoTenantId, Name = "مؤسسة دجلة للتوريد الغذائي", Contact = "0780-444-5566", IsActive = true, CreatedAtUtc = now });

        db.SupplierCurrencyBalances.AddRange(
            new SupplierCurrencyBalance { Id = Guid.NewGuid(), TenantId = DemoTenantId, SupplierId = s1Id, CurrencyCode = CurrencyCode.IQD, Balance = 0m, UpdatedAtUtc = now },
            new SupplierCurrencyBalance { Id = Guid.NewGuid(), TenantId = DemoTenantId, SupplierId = s1Id, CurrencyCode = CurrencyCode.USD, Balance = 0m, UpdatedAtUtc = now },
            new SupplierCurrencyBalance { Id = Guid.NewGuid(), TenantId = DemoTenantId, SupplierId = s2Id, CurrencyCode = CurrencyCode.IQD, Balance = 0m, UpdatedAtUtc = now },
            new SupplierCurrencyBalance { Id = Guid.NewGuid(), TenantId = DemoTenantId, SupplierId = s2Id, CurrencyCode = CurrencyCode.USD, Balance = 0m, UpdatedAtUtc = now });

        await db.SaveChangesAsync();
    }
}
