using System.Net;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Academy.Api.Tests;

/// <summary>
/// Step 8: New game on the random 7 by 7 board, and moves on the stored board. The board is known because every test
/// that needs it fixes the seed (see <see cref="KnownBoard"/>). Every rejection is followed by an independent GET.
/// The wall-move test (criterion 2) is written by the owner in OwnerWrittenRejectionTests.
/// </summary>
public class NewGameOnRandomBoardTests
{
    private const string internalSessionsUrl = "/internal/sessions";

    private static Task<SplitHost> StartHostWithKnownSeedAsync(out FixedSeedSource seeds, MessageCollector? messages = null)
    {
        seeds = new FixedSeedSource(KnownBoard.Seed);
        return SplitHost.StartAsync(messages, seeds);
    }

    private static bool HasWall(JsonNode board, int x, int y)
    {
        return board["walls"]!.AsArray().Any(wall => wall!["x"]!.GetValue<int>() == x && wall["y"]!.GetValue<int>() == y);
    }

    [Fact]
    public async Task Start_random_board_returns_walls_treasures_and_budget_but_no_seed()
    {
        // Arrange
        await using var host = await StartHostWithKnownSeedAsync(out _);

        // Act
        using var created = await GameCalls.CreateAsync(host, GameCalls.RandomBoardId);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode); // checked first so a 404 reads as a status failure
        var createdBody = await GameCalls.ReadJsonAsync(created);
        var id = createdBody["sessionId"]!.GetValue<string>();
        var later = await GameCalls.GetSessionAsync(host, id);
        using var storedResponse = await host.Store.GetAsync($"{internalSessionsUrl}/{id}");
        var stored = await GameCalls.ReadJsonAsync(storedResponse);

        // Assert: literal numbers for seed 42 (see KnownBoard).
        Assert.Equal("random-7x7", createdBody["boardId"]!.GetValue<string>());
        Assert.Equal(10, createdBody["board"]!["walls"]!.AsArray().Count);
        Assert.Equal(3, createdBody["board"]!["treasures"]!.AsArray().Count);
        Assert.True(HasWall(createdBody["board"]!, 0, 3));
        Assert.Equal(24, createdBody["board"]!["initialMoves"]!.GetValue<int>());
        Assert.Equal(24, createdBody["state"]!["movesRemaining"]!.GetValue<int>());
        Assert.True(JsonNode.DeepEquals(createdBody, later));
        foreach (var body in new[] { createdBody, later, stored })
        {
            Assert.False(body.AsObject().ContainsKey("seed"));
        }
    }

    [Fact]
    public async Task Seed_is_in_the_creation_log_line_with_request_id_and_session_id()
    {
        // Arrange
        var messages = new MessageCollector();
        await using var host = await StartHostWithKnownSeedAsync(out _, messages);

        // Act
        var id = await GameCalls.CreateSessionAsync(host, GameCalls.RandomBoardId, requestId: "req-8-seed");

        // Assert: one line carries all three (the seed 42 is written out, not read from the code).
        Assert.Contains(messages.Messages, line => line.Contains("seed", StringComparison.OrdinalIgnoreCase) && line.Contains("42") && line.Contains("req-8-seed") && line.Contains(id));
    }

    [Fact]
    public async Task Unknown_board_id_returns_404_and_stores_nothing()
    {
        // Arrange
        await using var host = await StartHostWithKnownSeedAsync(out _);

        // Act
        using var response = await GameCalls.CreateAsync(host, "no-such-board", requestId: "req-8-unknown");
        var body = await GameCalls.ReadJsonAsync(response);

        // Assert: nothing at all was sent to the store, so nothing was stored.
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("NOT_FOUND", body["code"]!.GetValue<string>());
        Assert.Equal("req-8-unknown", body["requestId"]!.GetValue<string>());
        Assert.Empty(host.Recorder.Calls);
    }

    [Fact]
    public async Task Move_after_win_on_generated_board_is_409_GAME_COMPLETE_and_GET_is_unchanged()
    {
        // Arrange: win the known board first (score 30), then keep the confirmed state.
        await using var host = await StartHostWithKnownSeedAsync(out _);
        var id = await GameCalls.CreateSessionAsync(host, GameCalls.RandomBoardId);
        await GameCalls.PlayAcceptedMovesAsync(host, id, KnownBoard.WinningMoves);
        var won = await GameCalls.GetSessionAsync(host, id);

        // Act
        using var response = await GameCalls.MoveAsync(host, id, "north", requestId: "req-8-complete");
        var body = await GameCalls.ReadJsonAsync(response);
        var after = await GameCalls.GetSessionAsync(host, id);

        // Assert
        Assert.Equal("won", won["state"]!["status"]!.GetValue<string>());
        Assert.Equal(30, won["state"]!["score"]!.GetValue<int>());
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("GAME_COMPLETE", body["code"]!.GetValue<string>());
        Assert.Equal("req-8-complete", body["requestId"]!.GetValue<string>());
        Assert.True(JsonNode.DeepEquals(won, after));
    }

    [Fact]
    public async Task Malformed_body_is_400_INVALID_REQUEST_and_GET_is_unchanged()
    {
        // Arrange: a generated-board session with one accepted move, so there is a confirmed state to compare with.
        await using var host = await StartHostWithKnownSeedAsync(out _);
        var id = await GameCalls.CreateSessionAsync(host, GameCalls.RandomBoardId);
        await GameCalls.PlayAcceptedMovesAsync(host, id, ["south"]);
        var before = await GameCalls.GetSessionAsync(host, id);

        // Act: the direction is missing.
        using var response = await GameCalls.PostActionAsync(host, id, "{\"type\":\"move\"}", requestId: "req-8-malformed");
        var body = await GameCalls.ReadJsonAsync(response);
        var after = await GameCalls.GetSessionAsync(host, id);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("INVALID_REQUEST", body["code"]!.GetValue<string>());
        Assert.Equal("req-8-malformed", body["requestId"]!.GetValue<string>());
        Assert.True(JsonNode.DeepEquals(before, after));
    }

    [Fact]
    public async Task East_East_South_South_on_reference_wins_with_score_10_and_GET_agrees()
    {
        // Arrange
        await using var host = await StartHostWithKnownSeedAsync(out _);
        var id = await GameCalls.CreateSessionAsync(host, GameCalls.ReferenceBoardId);

        // Act
        await GameCalls.PlayAcceptedMovesAsync(host, id, ["east", "east", "south"]);
        using var winning = await GameCalls.MoveAsync(host, id, "south");
        var winningBody = await GameCalls.ReadJsonAsync(winning);
        var later = await GameCalls.GetSessionAsync(host, id);

        // Assert: the reference board is the fixed 3 by 3 one, whatever the seed source says.
        Assert.Equal(HttpStatusCode.OK, winning.StatusCode);
        Assert.Equal("won", later["state"]!["status"]!.GetValue<string>());
        Assert.Equal(10, later["state"]!["score"]!.GetValue<int>());
        Assert.Equal(2, later["state"]!["movesRemaining"]!.GetValue<int>());
        Assert.Equal(3, later["board"]!["width"]!.GetValue<int>());
        Assert.True(JsonNode.DeepEquals(winningBody, later));
    }

    [Fact]
    public async Task Restart_returns_the_same_board_and_state()
    {
        // Arrange: a generated game two moves in. The seed changes afterwards, so a regenerated board would differ.
        await using var host = await StartHostWithKnownSeedAsync(out var seeds);
        var id = await GameCalls.CreateSessionAsync(host, GameCalls.RandomBoardId);
        await GameCalls.PlayAcceptedMovesAsync(host, id, KnownBoard.MovesNextToWall);
        var before = await GameCalls.GetSessionAsync(host, id);
        seeds.Seed = 7;

        // Act
        host.RestartGameApi();
        var after = await GameCalls.GetSessionAsync(host, id);

        // Assert
        Assert.True(JsonNode.DeepEquals(before, after));
        Assert.True(HasWall(after["board"]!, 0, 3));
        Assert.Equal(22, after["state"]!["movesRemaining"]!.GetValue<int>());
    }

    [Fact]
    public void Startup_with_a_missing_fallback_board_file_fails_with_UNAVAILABLE_FILE()
    {
        // Arrange: the setting names a path that does not exist.
        var path = Path.Combine(Path.GetTempPath(), "gfq-no-such-board-" + Guid.NewGuid().ToString("N") + ".json");
        using var factory = FactoryWithFallbackFile(path);

        // Act
        var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        // Assert
        Assert.Contains("UNAVAILABLE_FILE", error.ToString());
    }

    [Fact]
    public void Startup_with_a_damaged_fallback_board_file_fails_with_INVALID_FILE()
    {
        // Arrange
        var path = Path.Combine(Path.GetTempPath(), "gfq-bad-board-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(path, "{ this is not a board");
        try
        {
            using var factory = FactoryWithFallbackFile(path);

            // Act
            var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

            // Assert
            Assert.Contains("INVALID_FILE", error.ToString());
        }
        finally
        {
            File.Delete(path);
        }
    }

    // game-api alone (the store is never called at start-up), with only the fallback file setting changed.
    private static WebApplicationFactory<Program> FactoryWithFallbackFile(string path)
    {
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("SESSION_STORE_URL", "http://session-store.test");
            builder.UseSetting("FALLBACK_BOARD_FILE", path);
        });
    }
}
