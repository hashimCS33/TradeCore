using CodeVerseTrade.Application.Abstractions;
using CodeVerseTrade.Domain.Common;

namespace CodeVerseTrade.Application.Features.Auth;

public sealed class LogoutHandler
{
    private readonly IAuthService _authService;

    public LogoutHandler(IAuthService authService)
    {
        _authService = authService;
    }

    public Task<Result> HandleAsync(CancellationToken ct = default)
        => _authService.LogoutAsync(ct);
}

public sealed class GetCurrentUserHandler
{
    private readonly IAuthService _authService;

    public GetCurrentUserHandler(IAuthService authService)
    {
        _authService = authService;
    }

    public Task<Result<AuthUserDto>> HandleAsync(CancellationToken ct = default)
        => _authService.GetCurrentUserAsync(ct);
}
