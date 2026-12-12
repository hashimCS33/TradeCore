using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CodeVerseTrade.IntegrationTests;

public sealed class PublicDemoEndpointTests(TradeCoreWebFactory factory)
    : IClassFixture<TradeCoreWebFactory>
{
    private sealed class StubWebhookHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder)
        : HttpMessageHandler
    {
        public List<(string Body, string? Secret)> Captured { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var body = request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(cancellationToken);
            request.Headers.TryGetValues("X-TradeCore-Demo-Secret", out var secretValues);
            Captured.Add((body, secretValues?.FirstOrDefault()));
            return await responder(request, cancellationToken);
        }
    }

    [Fact]
    public async Task SubmitDemoRequest_WhenWebhookUnconfigured_Returns503NeverFalseSuccess()
    {
        using var isolatedFactory = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("DemoRequests:WebhookUrl", "");
        });
        using var client = isolatedFactory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/v1/public/demo-requests", new
        {
            fullName = "أحمد عبد الكريم",
            companyName = "شركة الفرات لتجارة المواد الغذائية",
            city = "بغداد",
            phone = "٠٧٧١٢٣٤٥٦٧٨",
            warehouseCount = 3
        });

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var text = await response.Content.ReadAsStringAsync();
        Assert.Contains("غير مهيأة", text);
    }

    [Fact]
    public async Task SubmitDemoRequest_WhenWebhookSucceeds_NormalizesArabicDigitsAndReturns202()
    {
        var stub = new StubWebhookHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));

        using var isolatedFactory = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("DemoRequests:WebhookUrl", "https://demo-webhook.tradecore.test/leads");
            builder.UseSetting("DemoRequests:WebhookSecret", "test-demo-secret");
            builder.ConfigureTestServices(services =>
            {
                services.AddHttpClient("DemoWebhook").ConfigurePrimaryHttpMessageHandler(() => stub);
            });
        });
        using var client = isolatedFactory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/v1/public/demo-requests", new
        {
            fullName = "أحمد عبد الكريم",
            companyName = "شركة الفرات لتجارة المواد الغذائية",
            city = "بغداد",
            phone = "٠٧٧١٢٣٤٥٦٧٨",
            warehouseCount = 3,
            notes = "طلب عرض تجريبي للمخازن"
        });

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(json.GetProperty("accepted").GetBoolean());
        Assert.True(json.GetProperty("deliveredViaWebhook").GetBoolean());
        Assert.False(string.IsNullOrWhiteSpace(json.GetProperty("requestId").GetString()));

        var delivered = Assert.Single(stub.Captured);
        Assert.Equal("test-demo-secret", delivered.Secret);
        Assert.Contains("\"phone\":\"07712345678\"", delivered.Body);
    }

    [Fact]
    public async Task SubmitDemoRequest_WhenWebhookFails_Returns503NeverFalseSuccess()
    {
        var stub = new StubWebhookHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)));

        using var isolatedFactory = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("DemoRequests:WebhookUrl", "https://demo-webhook.tradecore.test/leads");
            builder.ConfigureTestServices(services =>
            {
                services.AddHttpClient("DemoWebhook").ConfigurePrimaryHttpMessageHandler(() => stub);
            });
        });
        using var client = isolatedFactory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/v1/public/demo-requests", new
        {
            fullName = "أحمد عبد الكريم",
            companyName = "شركة الفرات",
            city = "بغداد",
            phone = "07712345678",
            warehouseCount = 2
        });

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Single(stub.Captured);
    }

    [Fact]
    public async Task SubmitDemoRequest_WithInvalidPayload_ReturnsBadRequest400InArabic()
    {
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/v1/public/demo-requests", new
        {
            fullName = "أ",
            companyName = "",
            city = "",
            phone = "123",
            warehouseCount = 0
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("بيانات طلب العرض التجريبي", body);
    }

    [Fact]
    public async Task SubmitDemoRequest_WithFilledHoneypot_Rejects400WithoutCallingWebhook()
    {
        var stub = new StubWebhookHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));

        using var isolatedFactory = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("DemoRequests:WebhookUrl", "https://demo-webhook.tradecore.test/leads");
            builder.ConfigureTestServices(services =>
            {
                services.AddHttpClient("DemoWebhook").ConfigurePrimaryHttpMessageHandler(() => stub);
            });
        });
        using var client = isolatedFactory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/v1/public/demo-requests", new
        {
            fullName = "Bot User",
            companyName = "Spam Corp",
            city = "Baghdad",
            phone = "07701234567",
            warehouseCount = 1,
            website = "https://spam.example.invalid"
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(stub.Captured);
    }

    [Fact]
    public async Task SubmitDemoRequest_ExceedingPerIpLimit_Returns429TooManyRequests()
    {
        var stub = new StubWebhookHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));

        using var isolatedFactory = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("RateLimiting:PublicDemoPermitLimit", "2");
            builder.UseSetting("DemoRequests:WebhookUrl", "https://demo-webhook.tradecore.test/leads");
            builder.ConfigureTestServices(services =>
            {
                services.AddHttpClient("DemoWebhook").ConfigurePrimaryHttpMessageHandler(() => stub);
            });
        });

        using var client = isolatedFactory.CreateClient();
        var payload = new
        {
            fullName = "علي حسن",
            companyName = "مكتب دجلة التجاري",
            city = "البصرة",
            phone = "07801234567",
            warehouseCount = 2
        };

        var r1 = await client.PostAsJsonAsync("/api/v1/public/demo-requests", payload);
        var r2 = await client.PostAsJsonAsync("/api/v1/public/demo-requests", payload);
        var r3 = await client.PostAsJsonAsync("/api/v1/public/demo-requests", payload);

        Assert.Equal(HttpStatusCode.Accepted, r1.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, r2.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, r3.StatusCode);
        var text = await r3.Content.ReadAsStringAsync();
        Assert.Contains("تم تجاوز الحد المسموح", text);
    }
}
