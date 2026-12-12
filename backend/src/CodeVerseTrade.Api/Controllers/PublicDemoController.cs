using System.Net.Http.Json;
using System.Text;
using CodeVerseTrade.Api.Filters;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace CodeVerseTrade.Api.Controllers;

[ApiController]
[Route("api/v1/public/demo-requests")]
public sealed class PublicDemoController(
    IConfiguration configuration,
    IHttpClientFactory httpClientFactory,
    ILogger<PublicDemoController> logger) : ControllerBase
{
    public sealed record PublicDemoRequest(
        string FullName,
        string CompanyName,
        string City,
        string Phone,
        int WarehouseCount = 1,
        string? Notes = null,
        string? Website = null);

    [HttpPost]
    [AllowAnonymous]
    [SkipCsrfValidation]
    [EnableRateLimiting("public-demo")]
    public async Task<IActionResult> Submit([FromBody] PublicDemoRequest request, CancellationToken ct)
    {
        // Reject automated honeypot submissions without calling downstream delivery or returning false success
        if (!string.IsNullOrWhiteSpace(request.Website))
        {
            logger.LogWarning("SecurityEvent=PublicDemoHoneypotTriggered");
            return BadRequest(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "طلب غير صالح",
                Detail = "تعذر قبول الطلب."
            });
        }

        var fullName = (request.FullName ?? string.Empty).Trim();
        var companyName = (request.CompanyName ?? string.Empty).Trim();
        var city = (request.City ?? string.Empty).Trim();
        var normalizedPhone = NormalizeDigits((request.Phone ?? string.Empty).Trim());
        var notes = request.Notes?.Trim();

        var errors = new Dictionary<string, string[]>();
        if (fullName.Length is < 2 or > 120)
            errors["fullName"] = ["يرجى إدخال الاسم الكامل (من 2 إلى 120 حرفاً)."];
        if (companyName.Length is < 2 or > 150)
            errors["companyName"] = ["يرجى إدخال اسم الشركة أو المكتب التجاري (من 2 إلى 150 حرفاً)."];
        if (city.Length is < 2 or > 80)
            errors["city"] = ["يرجى إدخال المحافظة أو المدينة."];

        var phoneDigitsCount = normalizedPhone.Count(char.IsDigit);
        if (normalizedPhone.Length is < 7 or > 25 || phoneDigitsCount < 7)
            errors["phone"] = ["يرجى إدخال رقم هاتف صحيح (7 أرقام على الأقل)."];

        if (request.WarehouseCount is < 1 or > 100)
            errors["warehouseCount"] = ["عدد المخازن يجب أن يكون بين 1 و 100."];

        if (notes is { Length: > 500 })
            errors["notes"] = ["الملاحظات يجب ألا تتجاوز 500 حرف."];

        if (errors.Count > 0)
        {
            return BadRequest(new ValidationProblemDetails(errors)
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "بيانات طلب العرض التجريبي غير مكتملة",
                Detail = errors.Values.SelectMany(v => v).FirstOrDefault()
            });
        }

        var requestId = Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
        var receivedAtUtc = DateTime.UtcNow;

        var webhookUrl = configuration["DemoRequests:WebhookUrl"]?.Trim();
        if (string.IsNullOrWhiteSpace(webhookUrl)
            || !Uri.TryCreate(webhookUrl, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps)
        {
            logger.LogError(
                "SecurityEvent=PublicDemoDeliveryUnconfigured RequestId={RequestId}; refusing false success.",
                requestId);
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new ProblemDetails
            {
                Status = StatusCodes.Status503ServiceUnavailable,
                Title = "خدمة استقبال الطلبات غير مهيأة",
                Detail = "تعذر إرسال طلب العرض التجريبي حالياً لأن قناة التسليم غير مهيأة. يرجى المحاولة لاحقاً أو التواصل مباشرة."
            });
        }

        try
        {
            var client = httpClientFactory.CreateClient("DemoWebhook");
            using var msg = new HttpRequestMessage(HttpMethod.Post, uri)
            {
                Content = JsonContent.Create(new
                {
                    requestId,
                    fullName,
                    companyName,
                    city,
                    phone = normalizedPhone,
                    warehouseCount = request.WarehouseCount,
                    notes,
                    receivedAtUtc
                })
            };

            var webhookSecret = configuration["DemoRequests:WebhookSecret"];
            if (!string.IsNullOrWhiteSpace(webhookSecret))
            {
                msg.Headers.TryAddWithoutValidation("X-TradeCore-Demo-Secret", webhookSecret);
            }

            using var response = await client.SendAsync(msg, ct);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning(
                    "SecurityEvent=PublicDemoDeliveryFailed StatusCode={StatusCode} RequestId={RequestId}",
                    (int)response.StatusCode,
                    requestId);
                return StatusCode(StatusCodes.Status503ServiceUnavailable, new ProblemDetails
                {
                    Status = StatusCodes.Status503ServiceUnavailable,
                    Title = "تعذر تسليم الطلب",
                    Detail = "تعذر تسليم طلب العرض التجريبي حالياً. يرجى المحاولة بعد قليل."
                });
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning(ex, "SecurityEvent=PublicDemoDeliveryException RequestId={RequestId}", requestId);
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new ProblemDetails
            {
                Status = StatusCodes.Status503ServiceUnavailable,
                Title = "تعذر تسليم الطلب",
                Detail = "تعذر الاتصال بخدمة استقبال الطلبات. يرجى المحاولة بعد قليل."
            });
        }

        logger.LogInformation(
            "SecurityEvent=PublicDemoRequestDelivered RequestId={RequestId} Company={CompanyName} City={City} Warehouses={WarehouseCount}",
            requestId,
            companyName,
            city,
            request.WarehouseCount);

        return Accepted(new
        {
            accepted = true,
            requestId,
            deliveredViaWebhook = true,
            message = "تم استلام طلب العرض التجريبي وتسليمه للفريق بنجاح. سيتواصل معك فريق تريدكور قريباً."
        });
    }

    private static string NormalizeDigits(string input)
    {
        if (string.IsNullOrEmpty(input)) return string.Empty;
        var sb = new StringBuilder(input.Length);
        foreach (var ch in input)
        {
            if (ch is >= '\u0660' and <= '\u0669')
                sb.Append((char)('0' + (ch - '\u0660')));
            else if (ch is >= '\u06F0' and <= '\u06F9')
                sb.Append((char)('0' + (ch - '\u06F0')));
            else
                sb.Append(ch);
        }
        return sb.ToString();
    }
}
