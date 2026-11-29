using System.Diagnostics;
using System.Net;
using Xunit;
using static Academy.Api.Tests.GameCalls;

namespace Academy.Api.Tests;

/// <summary>
/// Step 14a (the parent's review of step 14): routing ignores the case of the path and a trailing slash, so
/// POST /api/sessions/{id}/Actions and /actions/ reach the same move handler as /actions. The move must still take the request
/// gate and still produce the game.action span and the "Game action" log line (criterion 5 traces a failed move through them).
/// </summary>
public class ActionPathVariantTests
{
    private const string requestIdHeader = "X-Request-Id";
    private const string moveEastBody = "{\"type\":\"move\",\"direction\":\"east\"}";

    // A negative check ("the second move is still waiting") needs a bound. A request that is wrongly NOT gated finishes within
    // milliseconds, far inside this time; a gated one stays waiting for the whole time, so the test only waits when it passes.
    private static readonly TimeSpan gateProbeWait = TimeSpan.FromMilliseconds(300);

    // A real wait is never expected: this only stops a failing test from hanging for ever.
    private static readonly TimeSpan hangGuard = TimeSpan.FromSeconds(30);

    public static TheoryData<string> PathVariants() => new() { "Actions", "actions/", "ACTIONS" };

    private static async Task<HttpResponseMessage> PostMoveAtAsync(SplitHost host, string id, string lastSegment, string requestId)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/sessions/{id}/{lastSegment}") { Content = Json(moveEastBody) };
        request.Headers.Add(requestIdHeader, requestId);
        return await host.Game.SendAsync(request);
    }

    [Theory]
    [MemberData(nameof(PathVariants))]
    public async Task Move_sent_to_a_path_variant_produces_the_action_span_and_the_action_log_line(string lastSegment)
    {
        // Arrange: a listener that completes when the span with this request id has finished, and a collector for the log lines.
        var requestId = "req-14a-span-" + lastSegment.Trim('/');
        var spanSeen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == Telemetry.SourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = activity =>
            {
                if (activity.GetTagItem("requestId")?.ToString() == requestId)
                {
                    spanSeen.TrySetResult();
                }
            },
        };
        ActivitySource.AddActivityListener(listener);
        var logs = new ScopeCollector();
        await using var host = await SplitHost.StartAsync(extraLogProvider: logs);
        var id = await CreateSessionAsync(host, ReferenceBoardId);

        // Act
        using var response = await PostMoveAtAsync(host, id, lastSegment, requestId);

        // Assert: the move was accepted, and the span and the log line carry the request id (both can arrive just after the answer).
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await spanSeen.Task.WaitAsync(hangGuard);
        await logs.WaitForAsync(line => line.Text.StartsWith("Game action " + requestId + " completed 200 accepted", StringComparison.Ordinal)).WaitAsync(hangGuard);
    }

    [Theory]
    [MemberData(nameof(PathVariants))]
    public async Task Move_sent_to_a_path_variant_waits_for_the_request_gate(string lastSegment)
    {
        // Arrange: the first move (the plain path) is held inside the store write, so it holds the request gate.
        await using var host = await SplitHost.StartAsync();
        var id = await CreateSessionAsync(host, ReferenceBoardId);
        var saveReached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseSave = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Recorder.BeforeNextWrite = async () =>
        {
            saveReached.SetResult();
            await releaseSave.Task;
        };
        var first = MoveAsync(host, id, "east", "req-14a-first");
        await saveReached.Task.WaitAsync(hangGuard);

        // Act: a second move arrives on the path variant while the gate is held.
        var second = PostMoveAtAsync(host, id, lastSegment, "req-14a-second");
        var finishedEarly = await Task.WhenAny(second, Task.Delay(gateProbeWait)) == second;

        // Assert: it was still waiting behind the first move. The first move is let go before the assertions, so a failing
        // test ends cleanly instead of leaving a request hanging.
        releaseSave.SetResult();
        using var firstResponse = await first;
        using var secondResponse = await second;
        Assert.False(finishedEarly, "the second move was not held by the request gate");
        Assert.Equal(HttpStatusCode.OK, firstResponse.StatusCode);
        Assert.Equal(HttpStatusCode.OK, secondResponse.StatusCode);
    }
}
