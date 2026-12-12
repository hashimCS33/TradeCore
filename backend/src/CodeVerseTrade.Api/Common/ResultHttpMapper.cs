using CodeVerseTrade.Domain.Common;
using Microsoft.AspNetCore.Mvc;

namespace CodeVerseTrade.Api.Common;

public static class ResultHttpMapper
{
    public static IActionResult ToActionResult<T>(
        this ControllerBase controller,
        Result<T> result,
        int successStatusCode = StatusCodes.Status200OK)
    {
        if (result.IsSuccess)
        {
            if (result.IsIdempotentReplay)
                controller.Response.Headers["Idempotent-Replayed"] = "true";

            return successStatusCode == StatusCodes.Status201Created
                ? controller.StatusCode(StatusCodes.Status201Created, result.Value)
                : controller.Ok(result.Value);
        }

        return MapFailure(controller, result);
    }

    public static IActionResult ToActionResult(this ControllerBase controller, Result result)
    {
        if (result.IsSuccess)
            return controller.NoContent();

        return MapFailure(controller, result);
    }

    private static IActionResult MapFailure(ControllerBase controller, Result result)
    {
        if (result.ErrorType == ResultErrorType.Validation)
        {
            var problem = new ValidationProblemDetails(
                result.ValidationErrors is not null
                    ? new Dictionary<string, string[]>(result.ValidationErrors)
                    : new Dictionary<string, string[]>())
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "خطأ في التحقق من البيانات",
                Detail = result.ErrorMessage
            };
            return controller.BadRequest(problem);
        }

        var (status, title) = result.ErrorType switch
        {
            ResultErrorType.Unauthorized => (StatusCodes.Status401Unauthorized, "غير مصرح"),
            ResultErrorType.Forbidden => (StatusCodes.Status403Forbidden, "غير مصرح بالوصول"),
            ResultErrorType.NotFound => (StatusCodes.Status404NotFound, "غير موجود"),
            ResultErrorType.Conflict => (StatusCodes.Status409Conflict, "تعارض في البيانات"),
            _ => (StatusCodes.Status500InternalServerError, "خطأ في الخادم")
        };

        return controller.Problem(
            title: title,
            detail: result.ErrorMessage,
            statusCode: status);
    }
}
