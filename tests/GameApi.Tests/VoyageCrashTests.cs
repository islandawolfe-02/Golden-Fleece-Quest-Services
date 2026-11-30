using System.Net;
using System.Text.Json.Nodes;
using Xunit;

namespace Academy.Api.Tests;

/// <summary>
/// Step 21 (owner decision D6): on a generated board, a move into a rock or off the edge ends the voyage as lost
/// (HTTP 200, position, score and moves unchanged, version plus one). The reference board keeps the supplied 409 rule.
/// Every crash is followed by an independent GET. Seed 42 is the known board (see <see cref="KnownBoard"/>).
/// </summary>
public class VoyageCrashTests
{
    private const string southAnswer = """{"hint":{"action":{"type":"move","direction":"south"},"explanation":"South is open."},"source":"model","fallbackReason":null,"requestId":"from-hint"}""";

    private static async Task<(SplitHost Host, string Id)> StartKnownGameAsync(MessageCollector? messages = null, HttpMessageHandler? hintHandler = null)
    {
        var host = await SplitHost.StartAsync(messages, new FixedSeedSource(KnownBoard.Seed), hintHandler: hintHandler);
        var id = await GameCalls.CreateSessionAsync(host, GameCalls.RandomBoardId);
        return (host, id);
    }

    private static async Task<HttpResponseMessage> MoveWithKeyAsync(SplitHost host, string id, string direction, string key)
    {
        var json = "{\"type\":\"move\",\"direction\":\"" + direction + "\"}";
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/sessions/{id}/actions") { Content = GameCalls.Json(json) };
        request.Headers.TryAddWithoutValidation("Idempotency-Key", key);
        return await host.Game.SendAsync(request);
    }

    /// <summary>The stored version as the ETag of an independent GET (the version is not in the JSON body).</summary>
    private static async Task<string> GetEtagAsync(SplitHost host, string id)
    {
        using var response = await host.Game.GetAsync($"/api/sessions/{id}");
        return response.Headers.ETag!.Tag;
    }

    [Fact]
    public async Task Edge_move_on_generated_board_wrecks_the_voyage_with_200_and_the_GET_agrees()
    {
        // Arrange: a new known-board game; the ship is at (0,0), version 0, 30 moves.
        var (host, id) = await StartKnownGameAsync();
        await using var _ = host;

        // Act: north from (0,0) leaves the board.
        using var response = await GameCalls.MoveAsync(host, id, "north", requestId: "req-21-edge");
        var body = await GameCalls.ReadJsonAsync(response);
        var after = await GameCalls.GetSessionAsync(host, id);

        // Assert: literals from the plan.
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("lost", body["state"]!["status"]!.GetValue<string>());
        Assert.Equal(0, body["state"]!["position"]!["x"]!.GetValue<int>());
        Assert.Equal(0, body["state"]!["position"]!["y"]!.GetValue<int>());
        Assert.Equal(30, body["state"]!["movesRemaining"]!.GetValue<int>());
        Assert.Equal("\"1\"", response.Headers.ETag!.Tag);
        Assert.True(JsonNode.DeepEquals(body, after));
    }

    [Fact]
    public async Task Rock_move_on_the_known_board_wrecks_the_voyage_with_200_and_the_GET_agrees()
    {
        // Arrange: stand at (0,2), directly above the rock at (0,3); version 2, 28 moves left.
        var (host, id) = await StartKnownGameAsync();
        await using var _ = host;
        await GameCalls.PlayAcceptedMovesAsync(host, id, KnownBoard.MovesNextToWall);

        // Act
        using var response = await GameCalls.MoveAsync(host, id, KnownBoard.DirectionIntoWall, requestId: "req-21-rock");
        var body = await GameCalls.ReadJsonAsync(response);
        var after = await GameCalls.GetSessionAsync(host, id);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("lost", body["state"]!["status"]!.GetValue<string>());
        Assert.Equal(0, body["state"]!["position"]!["x"]!.GetValue<int>());
        Assert.Equal(2, body["state"]!["position"]!["y"]!.GetValue<int>());
        Assert.Equal(28, body["state"]!["movesRemaining"]!.GetValue<int>());
        Assert.Equal("\"3\"", response.Headers.ETag!.Tag);
        Assert.True(JsonNode.DeepEquals(body, after));
    }

    [Fact]
    public async Task Wall_on_the_reference_board_is_still_409_ILLEGAL_ACTION_and_the_GET_is_unchanged()
    {
        // Arrange: reference board, east to (1,0); the wall is at (1,1).
        await using var host = await SplitHost.StartAsync();
        var id = await GameCalls.CreateSessionAsync(host, GameCalls.ReferenceBoardId);
        await GameCalls.PlayAcceptedMovesAsync(host, id, ["east"]);
        var before = await GameCalls.GetSessionAsync(host, id);

        // Act
        using var response = await GameCalls.MoveAsync(host, id, "south", requestId: "req-21-ref");
        var body = await GameCalls.ReadJsonAsync(response);
        var after = await GameCalls.GetSessionAsync(host, id);

        // Assert
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("ILLEGAL_ACTION", body["code"]!.GetValue<string>());
        Assert.True(JsonNode.DeepEquals(before, after));
    }

    [Fact]
    public async Task Edge_on_the_reference_board_is_still_409_ILLEGAL_ACTION()
    {
        // Arrange
        await using var host = await SplitHost.StartAsync();
        var id = await GameCalls.CreateSessionAsync(host, GameCalls.ReferenceBoardId);

        // Act
        using var response = await GameCalls.MoveAsync(host, id, "north");
        var after = await GameCalls.GetSessionAsync(host, id);

        // Assert
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("playing", after["state"]!["status"]!.GetValue<string>());
        Assert.Equal("\"0\"", await GetEtagAsync(host, id));
    }

    [Fact]
    public async Task Move_after_a_crash_is_409_GAME_COMPLETE_and_the_GET_is_unchanged()
    {
        // Arrange
        var (host, id) = await StartKnownGameAsync();
        await using var _ = host;
        using var crash = await GameCalls.MoveAsync(host, id, "north");
        var wrecked = await GameCalls.GetSessionAsync(host, id);

        // Act
        using var response = await GameCalls.MoveAsync(host, id, "east", requestId: "req-21-after");
        var body = await GameCalls.ReadJsonAsync(response);
        var after = await GameCalls.GetSessionAsync(host, id);

        // Assert
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("GAME_COMPLETE", body["code"]!.GetValue<string>());
        Assert.True(JsonNode.DeepEquals(wrecked, after));
    }

    [Fact]
    public async Task Malformed_move_on_a_generated_board_is_still_400_and_does_not_wreck()
    {
        // Arrange
        var (host, id) = await StartKnownGameAsync();
        await using var _ = host;

        // Act
        using var response = await GameCalls.MoveAsync(host, id, "up");
        var after = await GameCalls.GetSessionAsync(host, id);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("playing", after["state"]!["status"]!.GetValue<string>());
        Assert.Equal("\"0\"", await GetEtagAsync(host, id));
    }

    [Fact]
    public async Task Replayed_crash_with_the_same_key_is_the_same_bytes_and_makes_no_second_change()
    {
        // Arrange: the first request wrecks the voyage and stores the key.
        var (host, id) = await StartKnownGameAsync();
        await using var _ = host;
        using var first = await MoveWithKeyAsync(host, id, "north", "crash-key-1");
        var firstText = await first.Content.ReadAsStringAsync();

        // Act: the same request again.
        using var replay = await MoveWithKeyAsync(host, id, "north", "crash-key-1");
        var replayText = await replay.Content.ReadAsStringAsync();
        var after = await GameCalls.GetSessionAsync(host, id);

        // Assert
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal(firstText, replayText);
        Assert.Equal("true", replay.Headers.GetValues("Idempotent-Replayed").Single());
        Assert.Equal("\"1\"", await GetEtagAsync(host, id));
    }

    [Fact]
    public async Task Crash_writes_one_log_line_with_the_request_id_and_the_reason()
    {
        // Arrange
        var messages = new MessageCollector();
        var (host, id) = await StartKnownGameAsync(messages);
        await using var _ = host;
        await GameCalls.PlayAcceptedMovesAsync(host, id, KnownBoard.MovesNextToWall);

        // Act: a rock, then (on a second game) an edge.
        using var rock = await GameCalls.MoveAsync(host, id, KnownBoard.DirectionIntoWall, requestId: "req-21-log-rock");
        var second = await GameCalls.CreateSessionAsync(host, GameCalls.RandomBoardId);
        using var edge = await GameCalls.MoveAsync(host, second, "north", requestId: "req-21-log-edge");

        // Assert
        Assert.Single(messages.Messages, line => line.Contains("wrecked") && line.Contains("req-21-log-rock") && line.Contains("WALL"));
        Assert.Single(messages.Messages, line => line.Contains("wrecked") && line.Contains("req-21-log-edge") && line.Contains("EDGE"));
    }

    [Fact]
    public async Task Hint_after_a_crash_is_answered_like_for_any_finished_game_and_changes_nothing()
    {
        // Arrange
        var (host, id) = await StartKnownGameAsync(hintHandler: new ScriptedHintHandler(HttpStatusCode.OK, southAnswer));
        await using var _ = host;
        using var crash = await GameCalls.MoveAsync(host, id, "north");
        var wrecked = await GameCalls.GetSessionAsync(host, id);

        // Act
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/sessions/{id}/hint") { Content = GameCalls.Json("{}") };
        using var response = await host.Game.SendAsync(request);
        var after = await GameCalls.GetSessionAsync(host, id);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(JsonNode.DeepEquals(wrecked, after));
    }
}
