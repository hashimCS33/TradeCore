using System.Security.Claims;
using CodeVerseTrade.Infrastructure.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CodeVerseTrade.Infrastructure.Identity;

/// <summary>
/// Zero-TTL cookie principal validator.
/// Verifies User.IsActive, User.SecurityStamp, and Tenant.IsActive on every authenticated request
/// via indexed primary-key lookups so deactivation, logout, or tenant suspension takes effect immediately.
/// </summary>
public static class ZeroTtlCookieValidator
{
    public static async Task ValidatePrincipalAsync(CookieValidatePrincipalContext context)
    {
        var principal = context.Principal;
        if (principal?.Identity?.IsAuthenticated != true)
            return;

        var userIdRaw = principal.FindFirstValue(ClaimTypes.NameIdentifier);
        var tenantIdRaw = principal.FindFirstValue(TradeClaimTypes.TenantId);
        var cookieStamp = principal.FindFirstValue("AspNet.Identity.SecurityStamp");

        if (!Guid.TryParse(userIdRaw, out var userId) || !Guid.TryParse(tenantIdRaw, out var tenantId))
        {
            await RejectAsync(context);
            return;
        }

        var db = context.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
        var user = await db.Users
            .AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new { u.Id, u.TenantId, u.IsActive, u.SecurityStamp })
            .FirstOrDefaultAsync(context.HttpContext.RequestAborted);

        if (user is null || !user.IsActive || user.TenantId != tenantId ||
            !string.Equals(user.SecurityStamp, cookieStamp, StringComparison.Ordinal))
        {
            await RejectAsync(context);
            return;
        }

        var tenant = await db.Tenants
            .AsNoTracking()
            .Where(t => t.Id == tenantId)
            .Select(t => new { t.Id, t.IsActive })
            .FirstOrDefaultAsync(context.HttpContext.RequestAborted);

        if (tenant is null || !tenant.IsActive)
        {
            // Keep principal rejected for inactive tenant so request cannot access tenant data
            context.HttpContext.Items["TenantInactive"] = true;
            await RejectAsync(context);
        }
    }

    private static async Task RejectAsync(CookieValidatePrincipalContext context)
    {
        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
    }
}
