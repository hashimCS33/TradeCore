using CodeVerseTrade.Application;
using CodeVerseTrade.Application.Abstractions;
using CodeVerseTrade.Infrastructure.Data;
using CodeVerseTrade.Infrastructure.Identity;
using CodeVerseTrade.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace CodeVerseTrade.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("Connection string 'DefaultConnection' is not configured.");

        services.AddHttpContextAccessor();
        services.AddScoped<HttpTenantContext>();
        services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<HttpTenantContext>());
        services.AddScoped<ICurrentUser>(sp => sp.GetRequiredService<HttpTenantContext>());
        services.AddSingleton<ITimeProvider, SystemTimeProvider>();

        services.AddDbContext<AppDbContext>(options =>
            options.UseSqlServer(connectionString, sql =>
            {
                sql.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName);
                sql.CommandTimeout(30);
            }));

        services.AddIdentity<ApplicationUser, IdentityRole<Guid>>(options =>
            {
                options.Password.RequireDigit = true;
                options.Password.RequireUppercase = true;
                options.Password.RequireLowercase = true;
                options.Password.RequireNonAlphanumeric = true;
                options.Password.RequiredLength = 10;
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(10);
                options.User.RequireUniqueEmail = true;
            })
            .AddEntityFrameworkStores<AppDbContext>()
            .AddDefaultTokenProviders();

        services.Configure<SecurityStampValidatorOptions>(options =>
        {
            options.ValidationInterval = TimeSpan.Zero;
        });

        services.AddScoped<ITradeStore, EfTradeStore>();
        services.AddScoped<ITransactionRunner, SqlTransactionRunner>();
        services.AddScoped<IIdempotencyStore, SqlIdempotencyStore>();
        services.AddScoped<IdentityAuthService>();
        services.AddScoped<IAuthService>(sp => sp.GetRequiredService<IdentityAuthService>());

        // Register all Application handlers & validators explicitly (no MediatR, no reflection scan)
        foreach (var serviceType in ApplicationRegistry.ScopedServiceTypes)
        {
            services.AddScoped(serviceType);
        }

        return services;
    }
}
