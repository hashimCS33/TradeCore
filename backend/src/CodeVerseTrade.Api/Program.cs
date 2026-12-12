using System.Net;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using CodeVerseTrade.Api.Filters;
using CodeVerseTrade.Api.Middleware;
using CodeVerseTrade.Infrastructure;
using CodeVerseTrade.Infrastructure.Data;
using CodeVerseTrade.Infrastructure.Identity;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// H-01: Suppress Kestrel Server header to reduce server fingerprinting
builder.WebHost.ConfigureKestrel(options => options.AddServerHeader = false);

builder.Services.AddInfrastructure(builder.Configuration);

builder.Services.ConfigureApplicationCookie(options =>
{
    options.Cookie.Name = "tradecore.auth";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
        ? CookieSecurePolicy.SameAsRequest
        : CookieSecurePolicy.Always;
    options.SlidingExpiration = true;
    options.ExpireTimeSpan = TimeSpan.FromHours(8);

    options.Events.OnValidatePrincipal = ZeroTtlCookieValidator.ValidatePrincipalAsync;
    options.Events.OnRedirectToLogin = async ctx =>
    {
        if (ctx.HttpContext.Items.ContainsKey("TenantInactive"))
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            await WriteProblemAsync(ctx.Response, new ProblemDetails
            {
                Status = StatusCodes.Status403Forbidden,
                Title = "غير مصرح بالوصول",
                Detail = "حساب الشركة غير نشط حالياً. يرجى التواصل مع إدارة المنصة."
            });
            return;
        }
        ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
        await WriteProblemAsync(ctx.Response, new ProblemDetails
        {
            Status = StatusCodes.Status401Unauthorized,
            Title = "غير مصرح",
            Detail = "انتهت الجلسة أو يرجى تسجيل الدخول للمتابعة."
        });
    };
    options.Events.OnRedirectToAccessDenied = async ctx =>
    {
        ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
        await WriteProblemAsync(ctx.Response, new ProblemDetails
        {
            Status = StatusCodes.Status403Forbidden,
            Title = "غير مصرح بالوصول",
            Detail = "ليس لديك الصلاحية الكافية لتنفيذ هذا الإجراء حسب دورك الوظيفي."
        });
    };
});

builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "X-CSRF-TOKEN";
    options.Cookie.Name = "tradecore.csrf";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
        ? CookieSecurePolicy.SameAsRequest
        : CookieSecurePolicy.Always;
});

var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
    ?? ["http://localhost:5173", "http://127.0.0.1:5173"];

builder.Services.AddCors(options =>
{
    options.AddPolicy("TradeCoreSpa", policy =>
    {
        policy.WithOrigins(allowedOrigins)
            .AllowCredentials()
            .WithHeaders("Content-Type", "X-CSRF-TOKEN", "Idempotency-Key")
            .WithMethods("GET", "POST", "PUT", "PATCH", "DELETE");
    });
});

// Risk 2: Per-client-IP login & public demo rate limiters (never global)
var loginPermitLimit = builder.Configuration.GetValue("RateLimiting:LoginPermitLimit", 20);
builder.Services.AddHttpClient("DemoWebhook", client =>
{
    client.Timeout = TimeSpan.FromSeconds(5);
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, token) =>
    {
        context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        await WriteProblemAsync(context.HttpContext.Response, new ProblemDetails
        {
            Status = StatusCodes.Status429TooManyRequests,
            Title = "تم تجاوز الحد المسموح",
            Detail = "تم تجاوز الحد المسموح من الطلبات. يرجى المحاولة بعد دقيقة."
        }, token);
    };
    options.AddPolicy("login", httpContext =>
    {
        var remoteIp = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter(remoteIp, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = loginPermitLimit,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true
        });
    });
    options.AddPolicy("public-demo", httpContext =>
    {
        var remoteIp = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        var limit = httpContext.RequestServices
            .GetRequiredService<IConfiguration>()
            .GetValue("RateLimiting:PublicDemoPermitLimit", 5);
        return RateLimitPartition.GetFixedWindowLimiter(remoteIp, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = limit,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true
        });
    });
});

builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();

builder.Services.AddControllers(options =>
    {
        options.Filters.Add<CsrfValidationFilter>();
    })
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    });

var app = builder.Build();

// Risk 2: Only trust X-Forwarded-For when explicit KnownProxies are configured (prevents IP spoofing)
var configuredProxies = app.Configuration.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>();
if (configuredProxies is { Length: > 0 })
{
    var forwardedOptions = new ForwardedHeadersOptions
    {
        ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
        ForwardLimit = 1
    };
    forwardedOptions.KnownProxies.Clear();
    foreach (var proxy in configuredProxies)
    {
        if (IPAddress.TryParse(proxy, out var ip))
            forwardedOptions.KnownProxies.Add(ip);
    }
    app.UseForwardedHeaders(forwardedOptions);
}

app.UseExceptionHandler(errorApp =>
{
    errorApp.Run(async context =>
    {
        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        await WriteProblemAsync(context.Response, new ProblemDetails
        {
            Status = StatusCodes.Status500InternalServerError,
            Title = "خطأ داخلي في الخادم",
            Detail = "حدث خطأ غير متوقع أثناء معالجة الطلب."
        });
    });
});

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();

    if (app.Configuration.GetValue("AutoSeedDemoData", true))
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.MigrateAsync();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        await DevDataSeeder.SeedDemoTenantAsync(db, userManager, roleManager);
    }
}
else
{
    app.UseHsts();
    app.UseHttpsRedirection();
}

app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseCors("TradeCoreSpa");
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapGet("/health", () => Results.Ok(new { status = "healthy" })).AllowAnonymous();

app.Run();

// WriteAsJsonAsync sets its own Content-Type, so the problem media type has to be passed to it.
static Task WriteProblemAsync(HttpResponse response, ProblemDetails problem, CancellationToken ct = default) =>
    response.WriteAsJsonAsync(problem, options: null, contentType: "application/problem+json; charset=utf-8", cancellationToken: ct);

public partial class Program;
