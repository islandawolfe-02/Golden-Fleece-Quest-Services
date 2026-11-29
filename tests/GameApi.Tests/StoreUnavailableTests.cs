using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Academy.Api.Tests;

/// <summary>
/// Step 4a: a session-store that is down or too slow gives 503 STORE_UNAVAILABLE with the request id, never 500.
/// The failure is thrown by a test handler, so nothing waits for the real 2 second timeout.
/// </summary>
public class StoreUnavailableTests
{
    private const string sessionsUrl = "/api/sessions";
    private const string requestIdHeader = "X-Request-Id";

    // Longer than the 10 second break of the circuit breaker (plan 3.7).
    private const int breakTimePassedSeconds = 11;

    /// <summary>Remembers every Warning message, so a test can look for the request id in it.</summary>
    private sealed class WarningCollector : ILoggerProvider, ILogger
    {
        internal List<string> Messages { get; } = [];

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel == LogLevel.Warning;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning)
            {
                lock (Messages)
                {
                    Messages.Add(formatter(state, exception));
                }
            }
        }

        public void Dispose()
        {
        }
    }

    private static StringContent Json(string json)
    {
        return new StringContent(json, Encoding.UTF8, "application/json");
    }

    private static async Task<JsonNode> ReadJsonAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadFromJsonAsync<JsonNode>();
        return body!;
    }

    private static async Task<string> CreateSessionAsync(SplitHost host)
    {
        using var response = await host.Game.PostAsync(sessionsUrl, Json("{\"boardId\":\"reference\"}"));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await ReadJsonAsync(response);
        return body["sessionId"]!.GetValue<string>();
    }

    private static async Task<HttpResponseMessage> MoveEastAsync(SplitHost host, string id, string requestId)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{sessionsUrl}/{id}/actions") { Content = Json("{\"type\":\"move\",\"direction\":\"east\"}") };
        request.Headers.Add(requestIdHeader, requestId);
        return await host.Game.SendAsync(request);
    }

    private static Exception ConnectionRefused()
    {
        return new HttpRequestException(HttpRequestError.ConnectionError, "Connection refused");
    }

    // The connection broke after the request was sent; the store may or may not have written the move.
    private static Exception ConnectionResetAfterSend()
    {
        return new HttpRequestException(HttpRequestError.ResponseEnded, "The connection was reset.");
    }

    // HttpClient reports its own timeout as a TaskCanceledException that wraps a TimeoutException.
    private static Exception StoreTimeout()
    {
        return new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout.", new TimeoutException());
    }

    private static async Task AssertStoreUnavailableAsync(HttpResponseMessage response, string requestId)
    {
        var body = await ReadJsonAsync(response);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("STORE_UNAVAILABLE", body["code"]!.GetValue<string>());
        Assert.Equal(requestId, body["requestId"]!.GetValue<string>());
    }

    [Fact]
    public async Task Store_refusing_connections_gives_503_STORE_UNAVAILABLE_with_request_id_on_create()
    {
        // Arrange
        await using var host = await SplitHost.StartAsync();
        host.Recorder.FailWith = ConnectionRefused();
        using var request = new HttpRequestMessage(HttpMethod.Post, sessionsUrl) { Content = Json("{\"boardId\":\"reference\"}") };
        request.Headers.Add(requestIdHeader, "req-4a-create");

        // Act
        using var response = await host.Game.SendAsync(request);

        // Assert
        await AssertStoreUnavailableAsync(response, "req-4a-create");
    }

    [Fact]
    public async Task Store_refusing_connections_gives_503_STORE_UNAVAILABLE_on_load()
    {
        // Arrange
        await using var host = await SplitHost.StartAsync();
        var id = await CreateSessionAsync(host);
        host.Recorder.FailWith = ConnectionRefused();
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{sessionsUrl}/{id}");
        request.Headers.Add(requestIdHeader, "req-4a-load");

        // Act
        using var response = await host.Game.SendAsync(request);

        // Assert
        await AssertStoreUnavailableAsync(response, "req-4a-load");
    }

    [Fact]
    public async Task Store_slower_than_the_timeout_gives_503_STORE_UNAVAILABLE()
    {
        // Arrange
        await using var host = await SplitHost.StartAsync();
        var id = await CreateSessionAsync(host);
        host.Recorder.FailWith = StoreTimeout();

        // Act
        using var response = await MoveEastAsync(host, id, "req-4a-slow");

        // Assert
        await AssertStoreUnavailableAsync(response, "req-4a-slow");
    }

    [Fact]
    public async Task Refused_connection_says_nothing_was_changed()
    {
        // Arrange: the request never reached the store, so "nothing was changed" is certain.
        await using var host = await SplitHost.StartAsync();
        var id = await CreateSessionAsync(host);
        host.Recorder.FailWith = ConnectionRefused();

        // Act
        using var response = await MoveEastAsync(host, id, "req-6-refused");
        var body = await ReadJsonAsync(response);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("The session store is not available right now; nothing was changed. Try again shortly.", body["message"]!.GetValue<string>());
    }

    [Fact]
    public async Task Timeout_says_the_result_is_unknown_because_the_store_may_have_committed()
    {
        // Arrange: a slow answer means the store may already have written the move.
        await using var host = await SplitHost.StartAsync();
        var id = await CreateSessionAsync(host);
        host.Recorder.FailWith = StoreTimeout();
        host.Recorder.FailOnlyWrites = true;

        // Act
        using var response = await MoveEastAsync(host, id, "req-6-timeout");
        var body = await ReadJsonAsync(response);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("STORE_UNAVAILABLE", body["code"]!.GetValue<string>());
        Assert.Equal("The session store did not answer in time; the result is unknown. Reload the session before trying again.", body["message"]!.GetValue<string>());
    }

    [Fact]
    public async Task Connection_reset_after_the_request_was_sent_says_the_result_is_unknown()
    {
        // Arrange
        await using var host = await SplitHost.StartAsync();
        var id = await CreateSessionAsync(host);
        host.Recorder.FailWith = ConnectionResetAfterSend();
        host.Recorder.FailOnlyWrites = true;

        // Act
        using var response = await MoveEastAsync(host, id, "req-6a-reset");
        var body = await ReadJsonAsync(response);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("The session store did not answer in time; the result is unknown. Reload the session before trying again.", body["message"]!.GetValue<string>());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_read_that_times_out_or_is_reset_still_says_nothing_was_changed(bool timeout)
    {
        // Arrange: a GET cannot change anything, so the result is never "unknown".
        await using var host = await SplitHost.StartAsync();
        var id = await CreateSessionAsync(host);
        host.Recorder.FailWith = timeout ? StoreTimeout() : ConnectionResetAfterSend();

        // Act
        using var response = await host.Game.GetAsync($"{sessionsUrl}/{id}");
        var body = await ReadJsonAsync(response);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("The session store is not available right now; nothing was changed. Try again shortly.", body["message"]!.GetValue<string>());
    }

    [Fact]
    public async Task Store_down_on_a_move_leaves_the_stored_state_unchanged()
    {
        // Arrange: one accepted move, then the store goes down for the next one.
        var clock = new ManualClock();
        await using var host = await SplitHost.StartAsync(clock: clock);
        var id = await CreateSessionAsync(host);
        using var first = await MoveEastAsync(host, id, "req-4a-first");
        var confirmed = await ReadJsonAsync(first);
        host.Recorder.FailWith = ConnectionRefused();

        // Act: the move fails (its load fails 3 times, so the circuit breaker opens), the store comes back, the break
        // time passes (step 11), and an independent GET reads the session.
        using var failed = await MoveEastAsync(host, id, "req-4a-down");
        host.Recorder.FailWith = null;
        clock.Advance(TimeSpan.FromSeconds(breakTimePassedSeconds));
        using var later = await host.Game.GetAsync($"{sessionsUrl}/{id}");
        var laterBody = await ReadJsonAsync(later);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, failed.StatusCode);
        Assert.True(JsonNode.DeepEquals(confirmed, laterBody));
    }

    [Fact]
    public async Task Client_cancelled_request_is_not_reported_as_503()
    {
        // Arrange: a cancellation that is not HttpClient's own timeout (no TimeoutException inside).
        await using var host = await SplitHost.StartAsync();
        var id = await CreateSessionAsync(host);
        host.Recorder.FailWith = new TaskCanceledException("The caller went away.");

        // Act
        using var response = await MoveEastAsync(host, id, "req-4a-cancel");

        // Assert
        Assert.NotEqual(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Fact]
    public async Task Store_down_is_logged_at_Warning_with_the_request_id()
    {
        // Arrange
        var warnings = new WarningCollector();
        await using var host = await SplitHost.StartAsync(warnings);
        var id = await CreateSessionAsync(host);
        host.Recorder.FailWith = ConnectionRefused();

        // Act
        using var response = await MoveEastAsync(host, id, "req-4a-log");

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Contains(warnings.Messages, message => message.Contains("req-4a-log"));
    }
}
