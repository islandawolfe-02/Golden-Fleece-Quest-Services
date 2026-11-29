using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Academy.Shared;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Academy.Hint.Tests;

/// <summary>
/// Step 14: the limits of the hint service. A body over 16 KB is answered 413 PAYLOAD_TOO_LARGE, and one generous
/// service-wide rate limit (a backstop, not a user limit) answers 429; the health routes are never counted.
/// </summary>
public class HintLimitsTests
{
    private const string hintUrl = "/internal/hint";

    // The hint service body limit (plan 3.8), written out here and not read from the code under test.
    private const int bodyLimitBytes = 16 * 1024;

    private static readonly TimeSpan window = TimeSpan.FromSeconds(10);

    private static WebApplicationFactory<Program> FactoryWith(RateLimitRule? backstop)
    {
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("MODEL_URL", "http://model.test");
            if (backstop is not null)
            {
                builder.ConfigureTestServices(services => services.AddSingleton(backstop));
            }
        });
    }

    private static StringContent Json(string text)
    {
        return new StringContent(text, Encoding.UTF8, "application/json");
    }

    [Fact]
    public async Task Oversized_body_returns_413_PAYLOAD_TOO_LARGE_with_the_request_id()
    {
        // Arrange: a body one byte over the limit.
        await using var factory = FactoryWith(null);
        using var client = factory.CreateClient();
        var start = "{\"padding\":\"";
        var tooBig = start + new string('x', bodyLimitBytes + 1 - start.Length - 2) + "\"}";
        using var request = new HttpRequestMessage(HttpMethod.Post, hintUrl) { Content = Json(tooBig) };
        request.Headers.Add("X-Request-Id", "req-14-hint-big");

        // Act
        using var response = await client.SendAsync(request);
        var body = (await response.Content.ReadFromJsonAsync<JsonNode>())!;

        // Assert
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal("PAYLOAD_TOO_LARGE", body["code"]!.GetValue<string>());
        Assert.Equal("req-14-hint-big", body["requestId"]!.GetValue<string>());
    }

    [Fact]
    public async Task Requests_over_the_backstop_get_429_with_Retry_After_and_request_id_and_health_is_not_counted()
    {
        // Arrange: two requests per window (each is a 400 for an empty body, which still counts).
        await using var factory = FactoryWith(new RateLimitRule(2, window));
        using var client = factory.CreateClient();
        for (var number = 0; number < 2; number++)
        {
            using var counted = await client.PostAsync(hintUrl, Json("{}"));
            Assert.Equal(HttpStatusCode.BadRequest, counted.StatusCode);
        }

        // Act
        using var request = new HttpRequestMessage(HttpMethod.Post, hintUrl) { Content = Json("{}") };
        request.Headers.Add("X-Request-Id", "req-14-hint-flood");
        using var response = await client.SendAsync(request);
        var body = (await response.Content.ReadFromJsonAsync<JsonNode>())!;

        // Assert
        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Equal("TOO_MANY_REQUESTS", body["code"]!.GetValue<string>());
        Assert.Equal("req-14-hint-flood", body["requestId"]!.GetValue<string>());
        Assert.InRange(response.Headers.RetryAfter!.Delta!.Value, TimeSpan.FromSeconds(1), window);
        using var health = await client.GetAsync("/health");
        using var healthz = await client.GetAsync("/healthz");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        Assert.Equal(HttpStatusCode.OK, healthz.StatusCode);
    }
}
