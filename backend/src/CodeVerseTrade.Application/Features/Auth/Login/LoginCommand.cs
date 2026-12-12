using CodeVerseTrade.Domain.Enums;

namespace CodeVerseTrade.Application.Features.Auth.Login;

public sealed record LoginCommand(string Email, string Password);

public sealed class LoginValidator
{
    public IReadOnlyDictionary<string, string[]> Validate(LoginCommand request)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(request.Email) || !request.Email.Contains('@'))
            errors["email"] = ["يرجى إدخال بريد إلكتروني صحيح."];
        if (string.IsNullOrWhiteSpace(request.Password))
            errors["password"] = ["يرجى إدخال كلمة المرور."];
        return errors;
    }
}
