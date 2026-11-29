using System.Net;
using System.Text.Json.Nodes;
using Polly.Timeout;
using Xunit;
using static Academy.Api.Tests.GameCalls;

namespace Academy.Api.Tests;

/// <summary>
/// Step 12 (criterion 4): game-api asks the hint service for advice using its OWN stored session, never the browser body,
/// and a hint never changes the game. The hint service is a <see cref="ScriptedHintHandler"/> (no socket).
/// </summary>
public class HintCallTests
{
    private const string sessionsUrl = "/api/sessions";
    private const string requestIdHeader = "X-Request-Id";

    // The hint service answer shape (plan 3.4); fallbackReason is internal and must not reach the browser.
    private const string southAnswer = """{"hint":{"action":{"type":"move","direction":"south"},"explanation":"South is open."},"source":"model","fallbackReason":null,"requestId":"from-hint"}""";
    private const string timeoutFallbackAnswer = """{"hint":{"action":{"type":"move","direction":"east"},"explanation":"Fallback (simulated model timed out): east is the first permitted direction in N, E, S, W order."},"source":"fallback","fallbackReason":"timeout","requestId":"from-hint"}""";

    // A state the browser invents: standing on the exit, all done. It must be ignored.
    private const string browserStateJson = """{"state":{"position":{"x":2,"y":2},"movesRemaining":1,"score":99,"collected":["t1"],"status":"won"}}""";

    private static async Task<HttpResponseMessage> HintAsync(SplitHost host, string id, string requestId, string bodyText = "{}")
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{sessionsUrl}/{id}/hint") { Content = Json(bodyText) };
        request.Headers.Add(requestIdHeader, requestId);
        return await host.Game.SendAsync(request);
    }

    [Fact]
    public async Task Hint_request_uses_the_stored_state_not_the_browser_body()
    {
        // Arrange: one move east, so the stored position is (1,0); the browser claims it is on the exit.
        var hintService = new ScriptedHintHandler(HttpStatusCode.OK, southAnswer);
        await using var host = await SplitHost.StartAsync(hintHandler: hintService);
        var id = await CreateSessionAsync(host, ReferenceBoardId);
        await PlayAcceptedMovesAsync(host, id, ["east"]);

        // Act
        using var response = await HintAsync(host, id, "req-12-stored", browserStateJson);

        // Assert: the hint service got the stored board and state (reference board, position (1,0), 5 moves left, score 0),
        // on its internal route, with the same request id.
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var sent = JsonNode.Parse(hintService.LastBody!)!;
        Assert.Equal("/internal/hint", hintService.LastPath);
        Assert.Equal("req-12-stored", hintService.LastRequestId);
        Assert.Equal("reference", sent["board"]!["id"]!.GetValue<string>());
        Assert.Equal(1, sent["state"]!["position"]!["x"]!.GetValue<int>());
        Assert.Equal(0, sent["state"]!["position"]!["y"]!.GetValue<int>());
        Assert.Equal(5, sent["state"]!["movesRemaining"]!.GetValue<int>());
        Assert.Equal(0, sent["state"]!["score"]!.GetValue<int>());
        Assert.Equal("playing", sent["state"]!["status"]!.GetValue<string>());
        Assert.Equal(1, sent["stateVersion"]!.GetValue<int>());
    }

    [Fact]
    public async Task Stored_state_is_identical_before_and_after_a_hint()
    {
        // Arrange
        await using var host = await SplitHost.StartAsync(hintHandler: new ScriptedHintHandler(HttpStatusCode.OK, southAnswer));
        var id = await CreateSessionAsync(host, ReferenceBoardId);
        await PlayAcceptedMovesAsync(host, id, ["east"]);
        var before = (await GetSessionAsync(host, id)).ToJsonString();

        // Act
        using var response = await HintAsync(host, id, "req-12-same");
        var after = (await GetSessionAsync(host, id)).ToJsonString();

        // Assert: the independent GET shows the same session, and the version (ETag) is still the one after the move.
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(before, after);
        using var tag = await host.Game.GetAsync($"{sessionsUrl}/{id}");
        Assert.Equal("\"1\"", tag.Headers.ETag!.Tag);
    }

    [Fact]
    public async Task Public_hint_answer_has_hint_source_and_request_id_but_not_the_internal_fallback_reason()
    {
        // Arrange: the hint service reports that its model timed out and it used its own fallback.
        var logs = new MessageCollector();
        await using var host = await SplitHost.StartAsync(extraLogProvider: logs, hintHandler: new ScriptedHintHandler(HttpStatusCode.OK, timeoutFallbackAnswer));
        var id = await CreateSessionAsync(host, ReferenceBoardId);

        // Act
        using var response = await HintAsync(host, id, "req-12-public");
        var body = (JsonObject)await ReadJsonAsync(response);

        // Assert: exactly the public keys (api-endpoints S1 row 5, plus stateVersion since step 16), our request id, and the reason only in the log.
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["hint", "requestId", "source", "stateVersion"], body.Select(pair => pair.Key).Order().ToArray());
        Assert.Equal("fallback", body["source"]!.GetValue<string>());
        Assert.Equal("req-12-public", body["requestId"]!.GetValue<string>());
        Assert.Contains(logs.Messages, line => line.Contains("timeout") && line.Contains("req-12-public"));
    }

    [Fact]
    public async Task Hint_unreachable_gives_503_HINT_UNAVAILABLE()
    {
        // Arrange: the hint service is stopped.
        var stopped = new ScriptedHintHandler(HttpStatusCode.OK, "", new HttpRequestException(HttpRequestError.ConnectionError, "Connection refused."));
        await using var host = await SplitHost.StartAsync(hintHandler: stopped);
        var id = await CreateSessionAsync(host, ReferenceBoardId);
        var before = (await GetSessionAsync(host, id)).ToJsonString();

        // Act
        using var response = await HintAsync(host, id, "req-12-down");
        var body = await ReadJsonAsync(response);

        // Assert: the supplied error code, the request id, and the game is unchanged.
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("HINT_UNAVAILABLE", body["code"]!.GetValue<string>());
        Assert.Equal("req-12-down", body["requestId"]!.GetValue<string>());
        Assert.Equal(before, (await GetSessionAsync(host, id)).ToJsonString());
    }

    [Fact]
    public async Task Hint_call_that_times_out_in_the_pipeline_gives_503_HINT_UNAVAILABLE()
    {
        // Arrange: the pipeline's own timeout fired.
        var slow = new ScriptedHintHandler(HttpStatusCode.OK, "", new TimeoutRejectedException("The hint call timed out."));
        await using var host = await SplitHost.StartAsync(hintHandler: slow);
        var id = await CreateSessionAsync(host, ReferenceBoardId);

        // Act
        using var response = await HintAsync(host, id, "req-12-slow");
        var body = await ReadJsonAsync(response);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("HINT_UNAVAILABLE", body["code"]!.GetValue<string>());
    }

    [Fact]
    public async Task Hint_breaker_opens_after_repeated_failures_and_the_hint_service_is_not_called()
    {
        // Arrange: the hint service answers 503 every time; three requests (the minimum throughput) open the breaker.
        var failing = new ScriptedHintHandler(HttpStatusCode.ServiceUnavailable, "");
        await using var host = await SplitHost.StartAsync(clock: new ManualClock(), hintHandler: failing);
        var id = await CreateSessionAsync(host, ReferenceBoardId);
        for (var number = 0; number < 3; number++)
        {
            using var failed = await HintAsync(host, id, $"req-12-fail-{number}");
        }

        // Act
        using var response = await HintAsync(host, id, "req-12-open");
        var body = await ReadJsonAsync(response);

        // Assert: still the honest 503, and the hint service saw only the first three.
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("HINT_UNAVAILABLE", body["code"]!.GetValue<string>());
        Assert.Equal(3, failing.Calls);
    }

    [Theory]
    [InlineData("application/json", "<html>oops</html>")]
    [InlineData("text/html", "<html>oops</html>")]
    [InlineData("text/plain", "")]
    public async Task Hint_service_answer_that_is_not_json_gives_503_HINT_UNAVAILABLE(string contentType, string text)
    {
        // Arrange (step 14a): a 200 whose body is not the JSON the hint service promises (a proxy page, for example).
        var odd = new ScriptedHintHandler(HttpStatusCode.OK, text, contentType: contentType);
        await using var host = await SplitHost.StartAsync(hintHandler: odd);
        var id = await CreateSessionAsync(host, ReferenceBoardId);
        var before = (await GetSessionAsync(host, id)).ToJsonString();

        // Act
        using var response = await HintAsync(host, id, "req-14a-odd");
        var body = await ReadJsonAsync(response);

        // Assert: the same clean answer as an unreachable hint service (not a 500), and the game is unchanged.
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("HINT_UNAVAILABLE", body["code"]!.GetValue<string>());
        Assert.Equal("req-14a-odd", body["requestId"]!.GetValue<string>());
        Assert.Equal(before, (await GetSessionAsync(host, id)).ToJsonString());
    }

    [Fact]
    public async Task Public_hint_answer_carries_the_state_version_it_was_computed_for()
    {
        // Arrange (step 16): two accepted moves, so the stored state is at version 2 (the moves made so far).
        var hintService = new ScriptedHintHandler(HttpStatusCode.OK, southAnswer);
        await using var host = await SplitHost.StartAsync(hintHandler: hintService);
        var id = await CreateSessionAsync(host, ReferenceBoardId);
        await PlayAcceptedMovesAsync(host, id, ["east", "east"]);

        // Act
        using var response = await HintAsync(host, id, "req-16-hint-version");
        var body = await ReadJsonAsync(response);

        // Assert: the browser can compare this number with the version of the state it shows, and see the advice may be one move behind.
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, body["stateVersion"]!.GetValue<int>());
    }
}
