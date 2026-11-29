using System.Net;
using Polly.Timeout;
using Xunit;
using static Academy.Api.Tests.GameCalls;

namespace Academy.Api.Tests;

/// <summary>
/// Step 11 (ADR 0006): retry, circuit breaker and Retry-After around the game-api to session-store calls. Failures are
/// injected by the test handler and the breaker clock is a <see cref="ManualClock"/>, so nothing waits.
/// </summary>
public class StoreResilienceTests
{
    private const string sessionsUrl = "/api/sessions";
    private const string requestIdHeader = "X-Request-Id";

    // The plan's literals (3.7), written out here and not read from the settings under test.
    private const int readTriesWithTwoRetries = 3;
    private const int retryAfterSeconds = 10;
    private static readonly TimeSpan breakDuration = TimeSpan.FromSeconds(retryAfterSeconds);

    private static HttpRequestException ResetAfterSend()
    {
        return new HttpRequestException(HttpRequestError.ResponseEnded, "The connection was reset.");
    }

    private static async Task<HttpResponseMessage> GetSessionAsync(SplitHost host, string id, string requestId)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{sessionsUrl}/{id}");
        request.Headers.Add(requestIdHeader, requestId);
        return await host.Game.SendAsync(request);
    }

    private static async Task<HttpResponseMessage> MoveEastAsync(SplitHost host, string id, string requestId)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{sessionsUrl}/{id}/actions") { Content = Json("{\"type\":\"move\",\"direction\":\"east\"}") };
        request.Headers.Add(requestIdHeader, requestId);
        return await host.Game.SendAsync(request);
    }

    // The breaker counts one outcome per request (step 13b). The create (a success) and two failed reads are 3 requests,
    // 2 of them failed (over 50 percent), so the breaker opens when the second read fails: the next request is not sent.
    private static async Task OpenTheBreakerAsync(SplitHost host, string id)
    {
        host.Recorder.ReadsToAnswerWith503 = int.MaxValue;
        for (var number = 0; number < 2; number++)
        {
            using var response = await GetSessionAsync(host, id, "req-11-open");
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        }
    }

    [Fact]
    public void Default_settings_equal_the_plan_values()
    {
        // Arrange and Act
        var settings = StoreResilienceSettings.Default;

        // Assert: the numbers of plan 3.7.
        Assert.Equal(TimeSpan.FromSeconds(1), settings.ReadAttemptTimeout);
        Assert.Equal(2, settings.ReadRetryCount);
        Assert.Equal(TimeSpan.FromMilliseconds(100), settings.ReadRetryBaseDelay);
        Assert.Equal(TimeSpan.FromSeconds(3.5), settings.ReadTotalTimeout);
        Assert.Equal(TimeSpan.FromSeconds(2), settings.WriteAttemptTimeout);
        Assert.Equal(0.5, settings.BreakerFailureRatio);
        Assert.Equal(TimeSpan.FromSeconds(30), settings.BreakerSamplingDuration);
        Assert.Equal(breakDuration, settings.BreakerBreakDuration);
    }

    [Fact]
    public async Task Read_is_retried_after_a_transient_503_then_succeeds()
    {
        // Arrange: the store answers 503 once (it is starting up), then works.
        await using var host = await SplitHost.StartAsync();
        var id = await CreateSessionAsync(host, ReferenceBoardId);
        host.Recorder.ReadsToAnswerWith503 = 1;
        var attemptsBefore = host.Recorder.Attempts;

        // Act
        using var response = await GetSessionAsync(host, id, "req-11-retry");

        // Assert: the player sees a normal 200, and the store was asked twice.
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, host.Recorder.Attempts - attemptsBefore);
    }

    [Fact]
    public async Task Read_retries_stop_at_the_limit_and_the_answer_is_503_STORE_UNAVAILABLE()
    {
        // Arrange: the store keeps answering 503. The breaker needs many calls to open here, so only the retry limit is tested.
        var manyCallsNeeded = StoreResilienceSettings.Default with { ReadRetryBaseDelay = TimeSpan.Zero, BreakerMinimumThroughput = 100 };
        await using var host = await SplitHost.StartAsync(resilience: manyCallsNeeded);
        var id = await CreateSessionAsync(host, ReferenceBoardId);
        host.Recorder.ReadsToAnswerWith503 = int.MaxValue;
        var attemptsBefore = host.Recorder.Attempts;

        // Act
        using var response = await GetSessionAsync(host, id, "req-11-limit");
        var body = await ReadJsonAsync(response);

        // Assert: 1 try plus 2 retries, then the honest 503 with the request id.
        Assert.Equal(readTriesWithTwoRetries, host.Recorder.Attempts - attemptsBefore);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("STORE_UNAVAILABLE", body["code"]!.GetValue<string>());
        Assert.Equal("req-11-limit", body["requestId"]!.GetValue<string>());
    }

    [Fact]
    public async Task Write_is_not_retried()
    {
        // Arrange: the save fails after the request was sent, so the store may have written the move.
        await using var host = await SplitHost.StartAsync();
        var id = await CreateSessionAsync(host, ReferenceBoardId);
        host.Recorder.FailWith = ResetAfterSend();
        host.Recorder.FailOnlyWrites = true;
        var attemptsBefore = host.Recorder.Attempts;

        // Act
        using var response = await MoveEastAsync(host, id, "req-11-write");

        // Assert: one load and exactly one save attempt (a blind second save is the double-move risk).
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(2, host.Recorder.Attempts - attemptsBefore);
    }

    [Fact]
    public async Task A_404_from_the_store_is_not_retried()
    {
        // Arrange
        await using var host = await SplitHost.StartAsync();
        var attemptsBefore = host.Recorder.Attempts;

        // Act
        using var response = await GetSessionAsync(host, "no-such-session", "req-11-404");

        // Assert: our own "not found" is an answer, not an outage, so one call only.
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(1, host.Recorder.Attempts - attemptsBefore);
    }

    [Fact]
    public async Task Timeout_from_the_pipeline_gives_503_with_the_result_unknown_for_a_write()
    {
        // Arrange: the pipeline's own timeout error (not the HttpClient one).
        await using var host = await SplitHost.StartAsync();
        var id = await CreateSessionAsync(host, ReferenceBoardId);
        host.Recorder.FailWith = new TimeoutRejectedException("The store call timed out.");
        host.Recorder.FailOnlyWrites = true;

        // Act
        using var response = await MoveEastAsync(host, id, "req-11-timeout");
        var body = await ReadJsonAsync(response);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("The session store did not answer in time; the result is unknown. Reload the session before trying again.", body["message"]!.GetValue<string>());
    }

    [Fact]
    public async Task Open_breaker_fails_fast_without_calling_the_store_and_says_Retry_After()
    {
        // Arrange
        var clock = new ManualClock();
        await using var host = await SplitHost.StartAsync(clock: clock);
        var id = await CreateSessionAsync(host, ReferenceBoardId);
        await OpenTheBreakerAsync(host, id);
        var attemptsBefore = host.Recorder.Attempts;

        // Act
        using var response = await GetSessionAsync(host, id, "req-11-fast");
        var body = await ReadJsonAsync(response);

        // Assert: no call reached the handler, and the player is told when to come back.
        Assert.Equal(attemptsBefore, host.Recorder.Attempts);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("STORE_UNAVAILABLE", body["code"]!.GetValue<string>());
        Assert.Equal("req-11-fast", body["requestId"]!.GetValue<string>());
        Assert.Equal(TimeSpan.FromSeconds(retryAfterSeconds), response.Headers.RetryAfter!.Delta);
        Assert.Equal("The session store is not available right now; nothing was changed. Try again shortly.", body["message"]!.GetValue<string>());
    }

    [Fact]
    public async Task Open_breaker_stops_a_move_before_anything_is_written()
    {
        // Arrange
        var clock = new ManualClock();
        await using var host = await SplitHost.StartAsync(clock: clock);
        var id = await CreateSessionAsync(host, ReferenceBoardId);
        await OpenTheBreakerAsync(host, id);
        var attemptsBefore = host.Recorder.Attempts;

        // Act
        using var response = await MoveEastAsync(host, id, "req-11-move");

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(attemptsBefore, host.Recorder.Attempts);
    }

    [Fact]
    public async Task Breaker_closes_after_a_good_probe_and_GET_returns_the_unchanged_state()
    {
        // Arrange: the breaker is open, the store is back, and the break time has passed.
        var clock = new ManualClock();
        await using var host = await SplitHost.StartAsync(clock: clock);
        var id = await CreateSessionAsync(host, ReferenceBoardId);
        using var before = await GetSessionAsync(host, id, "req-11-before");
        var stateBefore = await ReadJsonAsync(before);
        await OpenTheBreakerAsync(host, id);
        host.Recorder.ReadsToAnswerWith503 = 0;
        clock.Advance(breakDuration + TimeSpan.FromSeconds(1));

        // Act: the first call after the break is the probe.
        using var probe = await GetSessionAsync(host, id, "req-11-probe");
        using var next = await GetSessionAsync(host, id, "req-11-next");

        // Assert
        Assert.Equal(HttpStatusCode.OK, probe.StatusCode);
        Assert.Equal(HttpStatusCode.OK, next.StatusCode);
        Assert.Equal(stateBefore.ToJsonString(), (await ReadJsonAsync(next)).ToJsonString());
    }
}
