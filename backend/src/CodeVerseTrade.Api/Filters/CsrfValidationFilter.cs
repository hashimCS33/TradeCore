using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace CodeVerseTrade.Api.Filters;

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class SkipCsrfValidationAttribute : Attribute;

/// <summary>
/// Enforces X-CSRF-TOKEN validation on all authenticated state-changing requests
/// (POST, PUT, PATCH, DELETE) for cookie-based SPA authentication.
/// </summary>
public sealed class CsrfValidationFilter(IAntiforgery antiforgery) : IAsyncAuthorizationFilter
{
    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var method = context.HttpContext.Request.Method;
        if (HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method))
            return;

        if (context.ActionDescriptor.EndpointMetadata.OfType<SkipCsrfValidationAttribute>().Any())
            return;

        try
        {
            await antiforgery.ValidateRequestAsync(context.HttpContext);
        }
        catch (AntiforgeryValidationException)
        {
            context.Result = new ObjectResult(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "فشل التحقق الأمني (CSRF)",
                Detail = "رمز الحماية الأمني مفقود أو غير صالح. يرجى تحديث الصفحة والمحاولة مجدداً."
            })
            {
                StatusCode = StatusCodes.Status400BadRequest
            };
        }
    }
}
