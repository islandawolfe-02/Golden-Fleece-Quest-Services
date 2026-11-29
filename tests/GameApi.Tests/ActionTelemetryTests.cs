using System.Diagnostics;
using System.Net;
using Xunit;
using static Academy.Api.Tests.GameCalls;

namespace Academy.Api.Tests;

/// <summary>
/// Step 16 (criterion 5): every move leaves an action span and an action log line with its request id, also when the move is
/// refused before it runs (429 over the rate limit, 413 over the size limit), and the span path keeps working with or without
/// a collector. Only game-api actions make spans (ARCHITECTURE.md conflict 9). Expected texts are written out by hand.
/// </summary>
public class ActionTelemetryTests
{
    private const string requestIdHeader = "X-Request-Id";

    // A line or a span written after the response was sent still arrives in a few milliseconds; this only stops a failing test from waiting long.
    private static readonly TimeSpan guard = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan window = TimeSpan.FromSeconds(10);

    // Listens for the finished game.action spans and completes when the one with this request id has finished; its tags are kept.
    private sealed class SpanWatcher : IDisposable
    {
        private readonly ActivityListener listener;
        private readonly TaskCompletionSource<Dictionary<string, object?>> found = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal SpanWatcher(string requestId)
        {
            listener = new ActivityListener
            {
                ShouldListenTo = source => source.Name == Telemetry.SourceName,
                Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
                ActivityStopped = activity =>
                {
                    if (activity.GetTagItem("requestId")?.ToString() == requestId)
                    {
                        found.TrySetResult(activity.TagObjects.ToDictionary(tag => tag.Key, tag => tag.Value));
                    }
                },
            };
            ActivitySource.AddActivityListener(listener);
        }

        internal Task<Dictionary<string, object?>> Tags => found.Task;

        public void Dispose()
        {
            listener.Dispose();
        }
    }

    [Fact]
    public async Task Action_span_has_the_request_id_tag()
    {
        // Arrange
        using var watcher = new SpanWatcher("req-16-span");
        await using var host = await SplitHost.StartAsync();
        var id = await CreateSessionAsync(host, ReferenceBoardId);

        // Act
        using var response = await MoveAsync(host, id, "east", "req-16-span");

        // Assert: the span carries the request id, the status and the outcome (the supplied tags).
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var tags = await watcher.Tags.WaitAsync(guard);
        Assert.Equal("req-16-span", tags["requestId"]);
        Assert.Equal(200, tags["status"]);
        Assert.Equal("accepted", tags["outcome"]);
    }

    [Fact]
    public async Task No_collector_url_means_no_exporter_and_the_game_still_answers()
    {
        // Arrange: no COLLECTOR_URL (the default of SplitHost).
        using var watcher = new SpanWatcher("req-16-nocollector");
        await using var host = await SplitHost.StartAsync();
        var id = await CreateSessionAsync(host, ReferenceBoardId);

        // Act
        using var response = await MoveAsync(host, id, "east", "req-16-nocollector");

        // Assert: the move is answered, and the span is still made in process (it is simply not exported anywhere).
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var tags = await watcher.Tags.WaitAsync(guard);
        Assert.Equal("accepted", tags["outcome"]);
    }

    [Fact]
    public async Task Collector_url_receives_the_action_span_with_the_request_id()
    {
        // Arrange: a real loopback server (127.0.0.1 only) plays the collector.
        await using var collector = await LoopbackStub.StartAsync(_ => (200, "{}"));
        await using var host = await SplitHost.StartAsync(collectorUrl: collector.Address + "/v1/action-spans");
        var id = await CreateSessionAsync(host, ReferenceBoardId);

        // Act
        using var response = await MoveAsync(host, id, "east", "req-16-collected");

        // Assert: one record was posted for the move, carrying the request id and the outcome as tags.
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        // The span source is shared by every host in the test process, so the collector may also get spans of moves made by tests running at the same time: pick this one by its request id.
        var post = await collector.WaitForAsync(received => received.Method == "POST" && received.Body.Contains("req-16-collected", StringComparison.Ordinal)).WaitAsync(guard);

        Assert.Equal("/v1/action-spans", post.Path);
        Assert.Contains("\"requestId\":\"req-16-collected\"", post.Body);
        Assert.Contains("\"outcome\":\"accepted\"", post.Body);
    }

    [Theory]
    [InlineData("rate", 429)]
    [InlineData("size", 413)]
    public async Task Move_refused_by_a_limit_still_makes_the_action_log_line_and_span(string limit, int expectedStatus)
    {
        // Arrange: a limit of one move per window (already used), or a body over the 1 KB limit.
        var requestId = "req-16-" + limit;
        var logs = new ScopeCollector();
        using var watcher = new SpanWatcher(requestId);
        var rateLimits = new GameRateLimits { Moves = new Academy.Shared.RateLimitRule(1, window) };
        await using var host = await SplitHost.StartAsync(extraLogProvider: logs, rateLimits: rateLimits);
        var id = await CreateSessionAsync(host, ReferenceBoardId);
        var body = limit == "rate" ? "{\"type\":\"move\",\"direction\":\"east\"}" : "{\"type\":\"move\",\"direction\":\"east\",\"padding\":\"" + new string('x', 2000) + "\"}";
        if (limit == "rate")
        {
            using var used = await MoveAsync(host, id, "east", "req-16-used");
            Assert.Equal(HttpStatusCode.OK, used.StatusCode);
        }

        // Act
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/sessions/{id}/actions") { Content = Json(body) };
        request.Headers.Add(requestIdHeader, requestId);
        using var response = await host.Game.SendAsync(request);

        // Assert: refused, and still logged as a game action with the request id, and traced as a span.
        Assert.Equal(expectedStatus, (int)response.StatusCode);
        await logs.WaitForAsync(line => line.Text.StartsWith($"Game action {requestId} completed {expectedStatus} rejected", StringComparison.Ordinal)).WaitAsync(guard);
        var tags = await watcher.Tags.WaitAsync(guard);
        Assert.Equal(expectedStatus, tags["status"]);
        Assert.Equal("rejected", tags["outcome"]);
    }

    [Fact]
    public async Task An_exception_that_escapes_the_pipeline_is_logged_and_traced_as_500_rejected()
    {
        // Arrange: an invalid permit limit makes the rate limiter throw when it first builds the moves limiter, which is outside the error mapping.
        const string requestId = "req-20a-escape";
        var logs = new ScopeCollector();
        using var watcher = new SpanWatcher(requestId);
        var rateLimits = new GameRateLimits { Moves = new Academy.Shared.RateLimitRule(-1, window) };
        await using var host = await SplitHost.StartAsync(extraLogProvider: logs, rateLimits: rateLimits);
        var id = await CreateSessionAsync(host, ReferenceBoardId);

        // Act
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/sessions/{id}/actions") { Content = Json("{\"type\":\"move\",\"direction\":\"east\"}") };
        request.Headers.Add(requestIdHeader, requestId);
        using var response = await host.Game.SendAsync(request);
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode); // the test host answers an escaped exception with a 500 (developer page)

        // Assert: the line and the span say 500 rejected, not the untouched default 200 accepted.
        await logs.WaitForAsync(line => line.Text.StartsWith($"Game action {requestId} completed 500 rejected", StringComparison.Ordinal)).WaitAsync(guard);
        var tags = await watcher.Tags.WaitAsync(guard);
        Assert.Equal(500, tags["status"]);
        Assert.Equal("rejected", tags["outcome"]);
    }
}
