using System.Net;
using Microsoft.Data.Sqlite;
using Academy.Shared;
using Xunit;
using static Academy.Api.Tests.GameCalls;

namespace Academy.Api.Tests;

/// <summary>
/// Step 13a (the parent's step-10 review): the store's database lock wait must end BEFORE game-api gives up on a write,
/// so "result unknown" cannot happen because of a lock. A busy database answers 503 STORE_UNAVAILABLE with "nothing was
/// changed" (a real version mismatch stays 412), and (step 14a) the circuit breaker does not count that busy 503 as an outage.
/// </summary>
public class StoreBusyTests
{
    private const string requestIdHeader = "X-Request-Id";
    private const string nothingChangedMessage = "The session store is not available right now; nothing was changed. Try again shortly.";

    // Why 0.3: with the create (a success) and one failed save, 1 of 3 calls failed (33 percent), so a failure ratio of
    // 0.3 opens the breaker at the first busy answer without a long loop. The production ratio is 0.5.
    private const double lowFailureRatio = 0.3;

    private static async Task<HttpResponseMessage> MoveEastAsync(SplitHost host, string id, string requestId)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/sessions/{id}/actions") { Content = Json("{\"type\":\"move\",\"direction\":\"east\"}") };
        request.Headers.Add(requestIdHeader, requestId);
        return await host.Game.SendAsync(request);
    }

    [Fact]
    public void Store_lock_wait_is_shorter_than_the_game_api_write_attempt_timeout()
    {
        // Arrange: the two numbers that must stay in this order, so a lock timeout is answered by the store itself.
        var storeLockWait = TimeSpan.FromSeconds(StoreTimings.DatabaseLockWaitSeconds);
        var writeAttemptTimeout = StoreResilienceSettings.Default.WriteAttemptTimeout;

        // Act and Assert: clearly shorter (at most half), leaving room for the rest of the transaction.
        Assert.True(storeLockWait * 2 <= writeAttemptTimeout, $"lock wait {storeLockWait} must be at most half of the write attempt timeout {writeAttemptTimeout}");
    }

    [Fact]
    public async Task Move_while_the_database_is_locked_gives_503_nothing_changed_and_GET_shows_the_old_state()
    {
        // Arrange: a session, and another connection that holds the database write lock (as a hung writer would).
        await using var host = await SplitHost.StartAsync();
        var id = await CreateSessionAsync(host, ReferenceBoardId);
        using var before = await host.Game.GetAsync($"/api/sessions/{id}");
        var stateBefore = (await ReadJsonAsync(before))["state"]!.ToJsonString();
        await using var rival = new SqliteConnection($"Data Source={host.DatabasePath}");
        await rival.OpenAsync();
        await using var holdLock = rival.CreateCommand();
        holdLock.CommandText = "BEGIN IMMEDIATE";
        await holdLock.ExecuteNonQueryAsync();

        // Act: the store waits its real lock wait, then gives up. The rival lock is released before the independent GET.
        using var response = await MoveEastAsync(host, id, "req-13a-busy");
        var body = await ReadJsonAsync(response);
        holdLock.CommandText = "ROLLBACK";
        await holdLock.ExecuteNonQueryAsync();
        using var after = await host.Game.GetAsync($"/api/sessions/{id}");

        // Assert: told "nothing was changed" (not "result unknown") with the request id, and the stored state is untouched.
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("STORE_UNAVAILABLE", body["code"]!.GetValue<string>());
        Assert.Equal(nothingChangedMessage, body["message"]!.GetValue<string>());
        Assert.Equal("req-13a-busy", body["requestId"]!.GetValue<string>());
        Assert.Equal(stateBefore, (await ReadJsonAsync(after))["state"]!.ToJsonString());
    }

    [Fact]
    public async Task Store_busy_answers_do_not_open_the_circuit_breaker()
    {
        // Arrange (step 14a): the breaker would open on one failure in three calls here (see lowFailureRatio). The store's
        // own "busy" answer is not an outage: the store is up and says nothing was changed, so the next move must still reach it.
        var settings = StoreResilienceSettings.Default with { ReadRetryBaseDelay = TimeSpan.Zero, BreakerFailureRatio = lowFailureRatio };
        await using var host = await SplitHost.StartAsync(resilience: settings, clock: new ManualClock());
        var id = await CreateSessionAsync(host, ReferenceBoardId);
        host.Recorder.WritesToAnswerWithStoreBusy = 1;

        // Act: the first move gets the busy answer; the second is sent right after it.
        using var busy = await MoveEastAsync(host, id, "req-14a-first");
        var attemptsBefore = host.Recorder.Attempts;
        using var second = await MoveEastAsync(host, id, "req-14a-second");

        // Assert: the busy answer says nothing was changed; the second move reached the store and was accepted, with no Retry-After.
        Assert.Equal(HttpStatusCode.ServiceUnavailable, busy.StatusCode);
        Assert.Equal(nothingChangedMessage, (await ReadJsonAsync(busy))["message"]!.GetValue<string>());
        Assert.True(host.Recorder.Attempts > attemptsBefore);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Null(second.Headers.RetryAfter);
    }

    [Fact]
    public async Task A_store_503_that_does_not_say_nothing_was_changed_still_opens_the_circuit_breaker()
    {
        // Arrange: the same 503 STORE_UNAVAILABLE code, but a message without "nothing was changed" is not the store's busy answer.
        var settings = StoreResilienceSettings.Default with { ReadRetryBaseDelay = TimeSpan.Zero, BreakerFailureRatio = lowFailureRatio };
        await using var host = await SplitHost.StartAsync(resilience: settings, clock: new ManualClock());
        var id = await CreateSessionAsync(host, ReferenceBoardId);
        host.Recorder.WritesToAnswerWithStoreBusy = 1;
        host.Recorder.StoreBusyMessage = "The store is shutting down.";

        // Act
        using var first = await MoveEastAsync(host, id, "req-14a-down-first");
        var attemptsBefore = host.Recorder.Attempts;
        using var failFast = await MoveEastAsync(host, id, "req-14a-down-second");

        // Assert: the breaker is open, so the second move never reached the store.
        Assert.Equal(HttpStatusCode.ServiceUnavailable, first.StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, failFast.StatusCode);
        Assert.Equal(attemptsBefore, host.Recorder.Attempts);
        Assert.NotNull(failFast.Headers.RetryAfter);
    }
}
