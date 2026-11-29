using System.Net;
using System.Text;
using Academy.Shared;
using Xunit;
using static Academy.Api.Tests.GameCalls;

namespace Academy.Api.Tests;

/// <summary>
/// Step 14 (criteria 2 and 5): the limits at the service layer. A request over the rate limit is answered 429 and a body
/// over the size limit is answered 413, both with the request id, and neither changes the stored session. The request
/// gate now serialises only the actions, and the limiter runs before it. Expected numbers are written out by hand.
/// </summary>
public class LimitsTests
{
    private const string sessionsUrl = "/api/sessions";
    private const string requestIdHeader = "X-Request-Id";

    // The window of a rate limit, and the longest wait a Retry-After may name for it.
    private static readonly TimeSpan window = TimeSpan.FromSeconds(10);

    // A real wait is never expected: this only stops a failing test from hanging for ever.
    private static readonly TimeSpan hangGuard = TimeSpan.FromSeconds(30);

    // The body limit of game-api (plan 3.8), written out here and not read from the code under test.
    private const int gameApiBodyLimitBytes = 1024;

    // The body limit of the session-store, written out here.
    private const int storeBodyLimitBytes = 32 * 1024;

    private const string hintAnswer = """{"hint":{"action":{"type":"move","direction":"south"},"explanation":"South is open."},"source":"model","fallbackReason":null,"requestId":"x"}""";

    private static GameRateLimits MovesLimitedTo(int permits)
    {
        return new GameRateLimits { Moves = new RateLimitRule(permits, window) };
    }

    // A JSON object body that is exactly this many bytes long (an extra "padding" field fills it up).
    private static string BodyOfExactLength(string type, string direction, int totalBytes)
    {
        var start = "{\"type\":\"" + type + "\",\"direction\":\"" + direction + "\",\"padding\":\"";
        const string end = "\"}";
        return start + new string('x', totalBytes - start.Length - end.Length) + end;
    }

    private static async Task<HttpResponseMessage> HintAsync(SplitHost host, string id, string requestId)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{sessionsUrl}/{id}/hint") { Content = Json("{}") };
        request.Headers.Add(requestIdHeader, requestId);
        return await host.Game.SendAsync(request);
    }

    [Fact]
    public async Task Burst_above_the_limit_returns_429_with_Retry_After_and_request_id_and_GET_is_unchanged()
    {
        // Arrange: two moves per window; both are accepted (east to (1,0), east to the treasure at (2,0)).
        await using var host = await SplitHost.StartAsync(rateLimits: MovesLimitedTo(2));
        var id = await CreateSessionAsync(host, ReferenceBoardId);
        await PlayAcceptedMovesAsync(host, id, ["east", "east"]);
        var before = (await GetSessionAsync(host, id)).ToJsonString();

        // Act: the third move in the same window.
        using var response = await MoveAsync(host, id, "south", "req-14-burst");
        var body = await ReadJsonAsync(response);

        // Assert: 429 with the code, the request id and a Retry-After of 1 to 10 seconds; the stored state is the same.
        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Equal("TOO_MANY_REQUESTS", body["code"]!.GetValue<string>());
        Assert.Equal("req-14-burst", body["requestId"]!.GetValue<string>());
        Assert.Equal("req-14-burst", response.Headers.GetValues(requestIdHeader).Single());
        var retryAfter = response.Headers.RetryAfter!.Delta!.Value;
        Assert.InRange(retryAfter, TimeSpan.FromSeconds(1), window);
        Assert.Equal(before, (await GetSessionAsync(host, id)).ToJsonString());
    }

    [Fact]
    public async Task Unsafe_request_id_is_replaced_with_a_generated_one()
    {
        // Arrange: a limit of one move, already used.
        await using var host = await SplitHost.StartAsync(rateLimits: MovesLimitedTo(1));
        var id = await CreateSessionAsync(host, ReferenceBoardId);
        await PlayAcceptedMovesAsync(host, id, ["east"]);
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{sessionsUrl}/{id}/actions") { Content = Json("{\"type\":\"move\",\"direction\":\"east\"}") };
        request.Headers.TryAddWithoutValidation(requestIdHeader, "bad id <script>");

        // Act
        using var response = await host.Game.SendAsync(request);
        var body = await ReadJsonAsync(response);

        // Assert: the 429 carries a generated id ("req-" and 12 hex digits), the same in the header and the body, never the client's text.
        var generated = response.Headers.GetValues(requestIdHeader).Single();
        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Matches("^req-[0-9a-f]{12}$", generated);
        Assert.Equal(generated, body["requestId"]!.GetValue<string>());
        Assert.DoesNotContain("script", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Limiter_runs_before_the_gate()
    {
        // Arrange: the first move is held inside the store write, so it holds the request gate. The limit is one move.
        await using var host = await SplitHost.StartAsync(rateLimits: MovesLimitedTo(1));
        var id = await CreateSessionAsync(host, ReferenceBoardId);
        var saveReached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseSave = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Recorder.BeforeNextWrite = async () =>
        {
            saveReached.SetResult();
            await releaseSave.Task;
        };
        var first = MoveAsync(host, id, "east", "req-14-first");
        await saveReached.Task.WaitAsync(hangGuard);

        // Act: a second move over the limit arrives while the gate is held.
        var second = MoveAsync(host, id, "east", "req-14-second");
        await second.WaitAsync(hangGuard);

        // Assert: it was rejected at once (429) without waiting behind the gate, while the first move was still running.
        using var secondResponse = await second;
        Assert.Equal(HttpStatusCode.TooManyRequests, secondResponse.StatusCode);
        Assert.False(first.IsCompleted);
        releaseSave.SetResult();
        using var firstResponse = await first;
        Assert.Equal(HttpStatusCode.OK, firstResponse.StatusCode);
    }

    [Fact]
    public async Task Slow_hint_does_not_block_a_move()
    {
        // Arrange: the hint service holds the hint request until the test lets it go.
        var releaseHint = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var hintService = new ScriptedHintHandler(HttpStatusCode.OK, hintAnswer, waitFor: releaseHint.Task);
        await using var host = await SplitHost.StartAsync(hintHandler: hintService);
        var id = await CreateSessionAsync(host, ReferenceBoardId);
        var hint = HintAsync(host, id, "req-14-hint");
        await hintService.Arrived.WaitAsync(hangGuard);

        // Act: a move while the hint is still waiting.
        var move = MoveAsync(host, id, "east", "req-14-move");
        await move.WaitAsync(hangGuard);

        // Assert: the move was answered (200) while the hint was still in flight.
        using var moveResponse = await move;
        Assert.Equal(HttpStatusCode.OK, moveResponse.StatusCode);
        Assert.False(hint.IsCompleted);
        releaseHint.SetResult();
        using var hintResponse = await hint;
        Assert.Equal(HttpStatusCode.OK, hintResponse.StatusCode);
    }

    [Fact]
    public async Task Oversized_body_returns_413_PAYLOAD_TOO_LARGE_and_GET_is_unchanged()
    {
        // Arrange: a body one byte over the 1 KB limit.
        await using var host = await SplitHost.StartAsync();
        var id = await CreateSessionAsync(host, ReferenceBoardId);
        var before = (await GetSessionAsync(host, id)).ToJsonString();
        var tooBig = BodyOfExactLength("move", "east", gameApiBodyLimitBytes + 1);

        // Act
        using var response = await PostActionAsync(host, id, tooBig, "req-14-big");
        var body = await ReadJsonAsync(response);

        // Assert: nothing was read or written, so even a legal move body is refused, and the stored state is the same.
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal("PAYLOAD_TOO_LARGE", body["code"]!.GetValue<string>());
        Assert.Equal("req-14-big", body["requestId"]!.GetValue<string>());
        Assert.Equal(before, (await GetSessionAsync(host, id)).ToJsonString());
    }

    [Fact]
    public async Task Body_of_exactly_the_limit_is_not_refused_for_its_size()
    {
        // Arrange: exactly 1024 bytes, with a direction that does not exist, so the answer is the ordinary 400.
        await using var host = await SplitHost.StartAsync();
        var id = await CreateSessionAsync(host, ReferenceBoardId);
        var atTheLimit = BodyOfExactLength("move", "up", gameApiBodyLimitBytes);

        // Act
        using var response = await PostActionAsync(host, id, atTheLimit, "req-14-edge");
        var body = await ReadJsonAsync(response);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("INVALID_REQUEST", body["code"]!.GetValue<string>());
    }

    [Fact]
    public async Task Store_oversized_body_returns_413_PAYLOAD_TOO_LARGE_and_the_stored_session_is_unchanged()
    {
        // Arrange: a save body one byte over the store's 32 KB limit.
        await using var host = await SplitHost.StartAsync();
        var id = await CreateSessionAsync(host, ReferenceBoardId);
        using var beforeResponse = await host.Store.GetAsync($"/internal/sessions/{id}");
        var before = await beforeResponse.Content.ReadAsStringAsync();
        var tooBig = new StringContent("{\"padding\":\"" + new string('x', storeBodyLimitBytes) + "\"}", Encoding.UTF8, "application/json");

        // Act
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/internal/sessions/{id}/moves") { Content = tooBig };
        request.Headers.Add(requestIdHeader, "req-14-store");
        using var response = await host.Store.SendAsync(request);
        var body = await ReadJsonAsync(response);

        // Assert
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal("PAYLOAD_TOO_LARGE", body["code"]!.GetValue<string>());
        Assert.Equal("req-14-store", body["requestId"]!.GetValue<string>());
        using var afterResponse = await host.Store.GetAsync($"/internal/sessions/{id}");
        Assert.Equal(before, await afterResponse.Content.ReadAsStringAsync());
    }
}
