using CodeVerseTrade.Application.Abstractions;
using CodeVerseTrade.Domain.Common;

namespace CodeVerseTrade.Application.Features.Auth.Login;

public sealed class LoginHandler(IAuthService authService, LoginValidator validator)
{
    public async Task<Result<AuthUserDto>> HandleAsync(
        LoginCommand request,
        CancellationToken ct = default)
    {
        var errors = validator.Validate(request);
        if (errors.Count > 0)
            return Result<AuthUserDto>.ValidationFailure("بيانات تسجيل الدخول غير صالحة.", errors);

        return await authService.LoginAsync(request.Email.Trim(), request.Password, ct);
    }
}
