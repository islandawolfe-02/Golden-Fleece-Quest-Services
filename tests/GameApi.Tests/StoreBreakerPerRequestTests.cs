using System.Net;
using Xunit;
using static Academy.Api.Tests.GameCalls;

namespace Academy.Api.Tests;

/// <summary>
/// Step 13b (the parent's review of step 13): the circuit breaker counts one outcome per request, not one per try, and
/// only a store outage counts. Failures are injected by the test handler; nothing waits.
/// </summary>
public class StoreBreakerPerRequestTests
{
    private const string sessionsUrl = "/api/sessions";
    private const string requestIdHeader = "X-Request-Id";

    // More than the breaker's minimum throughput (3), so a breaker that counted these answers would be open by the end.
    private const int repeatedAnswers = 5;

    private static async Task<HttpResponseMessage> GetAsync(SplitHost host, string id, string requestId)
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

    [Fact]
    public async Task One_failed_read_leaves_the_breaker_closed_and_the_next_request_still_reaches_the_store()
    {
        // Arrange: the store fails all 3 tries of one read (1 try plus 2 retries), then is fine again.
        await using var host = await SplitHost.StartAsync(clock: new ManualClock());
        var id = await CreateSessionAsync(host, ReferenceBoardId);
        host.Recorder.ReadsToAnswerWith503 = 3;

        // Act
        using var failed = await GetAsync(host, id, "req-13b-failed");
        var attemptsAfterFailure = host.Recorder.Attempts;
        using var next = await GetAsync(host, id, "req-13b-next");

        // Assert: the one request failed with 503, and the next one was sent to the store and succeeded.
        Assert.Equal(HttpStatusCode.ServiceUnavailable, failed.StatusCode);
        Assert.Equal(HttpStatusCode.OK, next.StatusCode);
        Assert.Equal(attemptsAfterFailure + 1, host.Recorder.Attempts);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Conflict)]
    [InlineData(HttpStatusCode.PreconditionFailed)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task Repeated_non_outage_answers_never_open_the_breaker(HttpStatusCode answer)
    {
        // Arrange: the store keeps answering 400, 409, 412 or 500 (our bug or a defect, not an outage).
        await using var host = await SplitHost.StartAsync(clock: new ManualClock());
        var id = await CreateSessionAsync(host, ReferenceBoardId);
        host.Recorder.AnswerEveryCallWith = answer;
        var attemptsBefore = host.Recorder.Attempts;

        // Act
        var statuses = new List<HttpStatusCode>();
        for (var number = 0; number < repeatedAnswers; number++)
        {
            using var response = await GetAsync(host, id, $"req-13b-{number}");
            statuses.Add(response.StatusCode);
        }

        // Assert: every request reached the store exactly once (no retry, no fail-fast) and none was answered 503.
        Assert.Equal(repeatedAnswers, host.Recorder.Attempts - attemptsBefore);
        Assert.DoesNotContain(HttpStatusCode.ServiceUnavailable, statuses);

        // The breaker is still closed: a healthy store is reached at once.
        host.Recorder.AnswerEveryCallWith = null;
        using var healthy = await GetAsync(host, id, "req-13b-healthy");
        Assert.Equal(HttpStatusCode.OK, healthy.StatusCode);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.GatewayTimeout)]
    public async Task Write_answered_502_503_or_504_is_not_retried_and_the_result_is_unknown(HttpStatusCode answer)
    {
        // Arrange: a proxy or the store answers an outage status to the save, so the move may or may not have been written.
        await using var host = await SplitHost.StartAsync(clock: new ManualClock());
        var id = await CreateSessionAsync(host, ReferenceBoardId);
        host.Recorder.AnswerEveryCallWith = answer;
        host.Recorder.AnswerOnlyWrites = true;
        var attemptsBefore = host.Recorder.Attempts;

        // Act
        using var response = await MoveEastAsync(host, id, "req-13b-write");
        var body = await ReadJsonAsync(response);

        // Assert: one load and exactly one save, and the honest "result is unknown" message.
        Assert.Equal(2, host.Recorder.Attempts - attemptsBefore);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("The session store did not answer in time; the result is unknown. Reload the session before trying again.", body["message"]!.GetValue<string>());
    }

    [Fact]
    public async Task Write_answered_with_the_stores_own_busy_503_is_not_retried_and_nothing_was_changed()
    {
        // Arrange: the store itself says its database was busy (13a), so nothing was written.
        await using var host = await SplitHost.StartAsync(clock: new ManualClock());
        var id = await CreateSessionAsync(host, ReferenceBoardId);
        host.Recorder.WritesToAnswerWithStoreBusy = 1;
        var attemptsBefore = host.Recorder.Attempts;

        // Act
        using var response = await MoveEastAsync(host, id, "req-13b-busy");
        var body = await ReadJsonAsync(response);

        // Assert
        Assert.Equal(2, host.Recorder.Attempts - attemptsBefore);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("The session store is not available right now; nothing was changed. Try again shortly.", body["message"]!.GetValue<string>());
    }

    [Fact]
    public async Task Unreachable_store_is_logged_at_Warning_with_the_exception_type()
    {
        // Arrange
        var messages = new MessageCollector();
        await using var host = await SplitHost.StartAsync(extraLogProvider: messages, clock: new ManualClock());
        var id = await CreateSessionAsync(host, ReferenceBoardId);
        host.Recorder.FailWith = new HttpRequestException(HttpRequestError.ConnectionError, "Connection refused.");

        // Act
        using var response = await GetAsync(host, id, "req-13b-log");

        // Assert: a Warning line names the exception type and the kind of failure, so the log says why the store was "down".
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Contains(messages.Entries, entry => entry.Level == Microsoft.Extensions.Logging.LogLevel.Warning
            && entry.Text.Contains("HttpRequestException") && entry.Text.Contains("ConnectionError") && entry.Text.Contains("req-13b-log"));
    }

    [Fact]
    public void Backstop_timeout_is_longer_than_the_longest_pipeline_path()
    {
        // Arrange: the production numbers, and a changed read total that is much longer.
        var production = StoreResilienceSettings.Default;
        var slowReads = production with { ReadTotalTimeout = TimeSpan.FromSeconds(20) };

        // Act and Assert: the HttpClient's own limit never cuts a retrying read or a write short.
        Assert.True(production.BackstopTimeout > production.ReadTotalTimeout);
        Assert.True(production.BackstopTimeout > production.WriteAttemptTimeout);
        Assert.True(slowReads.BackstopTimeout > slowReads.ReadTotalTimeout);
    }
}
