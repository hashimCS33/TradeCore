using System.Security.Claims;
using CodeVerseTrade.Application.Abstractions;
using Microsoft.AspNetCore.Http;

namespace CodeVerseTrade.Infrastructure.Identity;

public static class TradeClaimTypes
{
    public const string TenantId = "tenant_id";
    public const string FullName = "full_name";
    public const string TenantActive = "tenant_active";
}

/// <summary>
/// Claim-bound tenant and user context. Never reads tenant ID from headers, query strings, or body.
/// </summary>
public sealed class HttpTenantContext(IHttpContextAccessor httpContextAccessor) : ITenantContext, ICurrentUser
{
    private ClaimsPrincipal? Principal => httpContextAccessor.HttpContext?.User;

    public bool IsAuthenticated => Principal?.Identity?.IsAuthenticated == true;

    public Guid TenantId
    {
        get
        {
            var raw = Principal?.FindFirstValue(TradeClaimTypes.TenantId);
            return Guid.TryParse(raw, out var id) ? id : Guid.Empty;
        }
    }

    public bool IsTenantActive
    {
        get
        {
            if (!IsAuthenticated) return false;
            var raw = Principal?.FindFirstValue(TradeClaimTypes.TenantActive);
            return !string.Equals(raw, "false", StringComparison.OrdinalIgnoreCase);
        }
    }

    public Guid UserId
    {
        get
        {
            var raw = Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
            return Guid.TryParse(raw, out var id) ? id : Guid.Empty;
        }
    }

    public string Email => Principal?.FindFirstValue(ClaimTypes.Email) ?? string.Empty;

    public string FullName => Principal?.FindFirstValue(TradeClaimTypes.FullName) ?? string.Empty;

    public string Role => Principal?.FindFirstValue(ClaimTypes.Role) ?? string.Empty;

    public bool IsInRole(string role) =>
        Principal?.IsInRole(role) == true ||
        string.Equals(Role, role, StringComparison.OrdinalIgnoreCase);
}

public sealed class SystemTimeProvider : ITimeProvider
{
    public DateTime UtcNow => DateTime.UtcNow;
}
