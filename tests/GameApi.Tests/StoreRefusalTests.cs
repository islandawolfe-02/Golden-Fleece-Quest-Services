using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Xunit;
using static Academy.Api.Tests.GameCalls;

namespace Academy.Api.Tests;

/// <summary>
/// Step 14a (the parent's review of step 14): the session-store has its own limits, and game-api must answer clearly when
/// the store refuses a write for one of them. A 429 is "busy, nothing was changed, come back after Retry-After" (503
/// STORE_UNAVAILABLE); a 413 is a clean 413 PAYLOAD_TOO_LARGE. Neither is a 500, and the stored state stays the same.
/// </summary>
public class StoreRefusalTests
{
    private const string requestIdHeader = "X-Request-Id";
    private const string storeTooManyBody = """{"code":"TOO_MANY_REQUESTS","message":"Too many requests; nothing was changed. Try again shortly.","requestId":"x"}""";
    private const string storeTooLargeBody = """{"code":"PAYLOAD_TOO_LARGE","message":"The request body is too large; nothing was changed.","requestId":"x"}""";

    private static async Task<HttpResponseMessage> MoveEastAsync(SplitHost host, string id, string requestId)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/sessions/{id}/actions") { Content = Json("{\"type\":\"move\",\"direction\":\"east\"}") };
        request.Headers.Add(requestIdHeader, requestId);
        return await host.Game.SendAsync(request);
    }

    private static HttpResponseMessage StoreAnswer(HttpStatusCode status, string body, int? retryAfterSeconds = null)
    {
        var response = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        if (retryAfterSeconds is not null)
        {
            response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(retryAfterSeconds.Value));
        }

        return response;
    }

    [Fact]
    public async Task Store_429_gives_503_STORE_UNAVAILABLE_nothing_changed_with_the_stores_Retry_After()
    {
        // Arrange: the store refuses the save because it is over its own rate limit; it asks for 7 seconds.
        await using var host = await SplitHost.StartAsync();
        var id = await CreateSessionAsync(host, ReferenceBoardId);
        var before = (await GetSessionAsync(host, id)).ToJsonString();
        host.Recorder.WriteAnswer = () => StoreAnswer(HttpStatusCode.TooManyRequests, storeTooManyBody, retryAfterSeconds: 7);

        // Act
        using var response = await MoveEastAsync(host, id, "req-14a-429");
        var body = await ReadJsonAsync(response);
        host.Recorder.WriteAnswer = null;

        // Assert: told "nothing was changed" (the request never ran), the wait is kept, and the stored state is the same.
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("STORE_UNAVAILABLE", body["code"]!.GetValue<string>());
        Assert.Equal("The session store is not available right now; nothing was changed. Try again shortly.", body["message"]!.GetValue<string>());
        Assert.Equal("req-14a-429", body["requestId"]!.GetValue<string>());
        Assert.Equal(TimeSpan.FromSeconds(7), response.Headers.RetryAfter!.Delta);
        Assert.Equal(before, (await GetSessionAsync(host, id)).ToJsonString());
    }

    [Fact]
    public async Task Store_429_without_Retry_After_still_names_a_wait_of_at_least_one_second()
    {
        // Arrange
        await using var host = await SplitHost.StartAsync();
        var id = await CreateSessionAsync(host, ReferenceBoardId);
        host.Recorder.WriteAnswer = () => StoreAnswer(HttpStatusCode.TooManyRequests, storeTooManyBody);

        // Act
        using var response = await MoveEastAsync(host, id, "req-14a-429-bare");

        // Assert: a Retry-After of 0 would mean "retry now", so the smallest wait named is one second.
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(TimeSpan.FromSeconds(1), response.Headers.RetryAfter!.Delta);
    }

    [Fact]
    public async Task Store_413_gives_a_clean_413_PAYLOAD_TOO_LARGE_and_the_stored_state_is_unchanged()
    {
        // Arrange: the store refuses the save because its body is over the store's limit.
        await using var host = await SplitHost.StartAsync();
        var id = await CreateSessionAsync(host, ReferenceBoardId);
        var before = (await GetSessionAsync(host, id)).ToJsonString();
        host.Recorder.WriteAnswer = () => StoreAnswer(HttpStatusCode.RequestEntityTooLarge, storeTooLargeBody);

        // Act
        using var response = await MoveEastAsync(host, id, "req-14a-413");
        var body = await ReadJsonAsync(response);
        host.Recorder.WriteAnswer = null;

        // Assert: a clear 413 in the one error shape (not a 500), with the request id.
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal("PAYLOAD_TOO_LARGE", body["code"]!.GetValue<string>());
        Assert.Equal("req-14a-413", body["requestId"]!.GetValue<string>());
        Assert.Equal(before, (await GetSessionAsync(host, id)).ToJsonString());
    }
}
