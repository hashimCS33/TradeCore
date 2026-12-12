using CodeVerseTrade.Api.Common;
using CodeVerseTrade.Api.Filters;
using CodeVerseTrade.Application.Abstractions;
using CodeVerseTrade.Application.Features.Auth;
using CodeVerseTrade.Application.Features.Auth.Login;
using CodeVerseTrade.Domain.Enums;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace CodeVerseTrade.Api.Controllers;

[ApiController]
[Route("api/v1/auth")]
public sealed class AuthController(
    LoginHandler loginHandler,
    LogoutHandler logoutHandler,
    GetCurrentUserHandler getCurrentUserHandler,
    IAuthService authService,
    ITenantContext tenantContext,
    IAntiforgery antiforgery) : ControllerBase
{
    [HttpGet("csrf")]
    [AllowAnonymous]
    public IActionResult GetCsrfToken()
    {
        var tokens = antiforgery.GetAndStoreTokens(HttpContext);
        return Ok(new { csrfToken = tokens.RequestToken });
    }

    [HttpPost("login")]
    [AllowAnonymous]
    [SkipCsrfValidation]
    [EnableRateLimiting("login")]
    public async Task<IActionResult> Login([FromBody] LoginCommand command, CancellationToken ct)
    {
        var result = await loginHandler.HandleAsync(command, ct);
        if (!result.IsSuccess)
            return this.ToActionResult(result);

        var tokens = antiforgery.GetAndStoreTokens(HttpContext);
        return Ok(new
        {
            user = result.Value,
            csrfToken = tokens.RequestToken
        });
    }

    [HttpPost("logout")]
    [Authorize]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        var result = await logoutHandler.HandleAsync(ct);
        return this.ToActionResult(result);
    }

    [HttpGet("me")]
    [Authorize]
    public async Task<IActionResult> Me(CancellationToken ct)
    {
        var result = await getCurrentUserHandler.HandleAsync(ct);
        return this.ToActionResult(result);
    }

    [HttpPost("/api/v1/users/{userId:guid}/deactivate")]
    [Authorize(Roles = TradeRoles.Owner)]
    public async Task<IActionResult> DeactivateUser(Guid userId, CancellationToken ct)
    {
        var result = await authService.DeactivateUserAsync(tenantContext.TenantId, userId, ct);
        return this.ToActionResult(result);
    }
}
