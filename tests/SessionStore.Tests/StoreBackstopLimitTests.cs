using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Academy.Shared;
using Xunit;

namespace Academy.SessionStore.Tests;

/// <summary>
/// Step 14: the session-store has one generous rate limit for the whole service, a backstop against a loop with a bug (not a
/// user limit). It answers 429 with the request id and Retry-After, and the health routes are never counted.
/// </summary>
public class StoreBackstopLimitTests
{
    private static readonly TimeSpan window = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task Requests_over_the_backstop_get_429_with_Retry_After_and_request_id_and_health_is_not_counted()
    {
        // Arrange: two requests per window.
        await using var host = await StoreHost.StartMigratedWithBackstopAsync(new RateLimitRule(2, window));
        for (var number = 0; number < 2; number++)
        {
            using var counted = await host.Client.GetAsync("/internal/sessions/unknown");
            Assert.Equal(HttpStatusCode.NotFound, counted.StatusCode);
        }

        // Act: the third request, with a request id.
        using var request = new HttpRequestMessage(HttpMethod.Get, "/internal/sessions/unknown");
        request.Headers.Add("X-Request-Id", "req-14-backstop");
        using var response = await host.Client.SendAsync(request);
        var body = (await response.Content.ReadFromJsonAsync<JsonNode>())!;

        // Assert
        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Equal("TOO_MANY_REQUESTS", body["code"]!.GetValue<string>());
        Assert.Equal("req-14-backstop", body["requestId"]!.GetValue<string>());
        Assert.InRange(response.Headers.RetryAfter!.Delta!.Value, TimeSpan.FromSeconds(1), window);

        // The probes must keep working even when the service is busy.
        using var health = await host.Client.GetAsync("/health");
        using var healthz = await host.Client.GetAsync("/healthz");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        Assert.Equal(HttpStatusCode.OK, healthz.StatusCode);
    }

    [Theory]
    [InlineData("/Health")]
    [InlineData("/HEALTHZ")]
    [InlineData("/health/")]
    public async Task Health_probe_written_in_another_case_or_with_a_trailing_slash_is_not_counted(string probePath)
    {
        // Arrange (step 14a): a backstop of one request per window, and the health route answers whatever the case (routing ignores case).
        await using var host = await StoreHost.StartMigratedWithBackstopAsync(new RateLimitRule(1, window));

        // Act: three probes in a row.
        var statuses = new List<HttpStatusCode>();
        for (var number = 0; number < 3; number++)
        {
            using var probe = await host.Client.GetAsync(probePath);
            statuses.Add(probe.StatusCode);
        }

        // Assert: none of them was counted, so none was refused.
        Assert.All(statuses, status => Assert.Equal(HttpStatusCode.OK, status));
    }
}
