using System.Net;
using System.Text.Json.Nodes;
using Xunit;

namespace Academy.Api.Tests;

/// <summary>
/// Step 10 pre-fix: the order of the checks on a move is documented and tested. The version check (412) comes before
/// the rules (409), so a stale If-Match on a finished game is 412, not GAME_COMPLETE.
/// </summary>
public class MoveCheckOrderTests
{
    // The reference board's winning route (plan): East, East, South, South, score 10, version 4 afterwards.
    private static readonly string[] winningMoves = ["east", "east", "south", "south"];

    private static async Task<HttpResponseMessage> MoveAfterWinAsync(SplitHost host, string id, string ifMatch)
    {
        var json = "{\"type\":\"move\",\"direction\":\"north\"}";
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/sessions/{id}/actions") { Content = GameCalls.Json(json) };
        request.Headers.Add("X-Request-Id", "req-order");
        request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        return await host.Game.SendAsync(request);
    }

    [Fact]
    public async Task Stale_If_Match_on_a_completed_game_is_412_not_409_and_GET_is_unchanged()
    {
        // Arrange: a won game at version 4.
        await using var host = await SplitHost.StartAsync();
        var id = await GameCalls.CreateSessionAsync(host, GameCalls.ReferenceBoardId);
        await GameCalls.PlayAcceptedMovesAsync(host, id, winningMoves);
        var before = await GameCalls.GetSessionAsync(host, id);

        // Act: a move that names an old version.
        using var response = await MoveAfterWinAsync(host, id, "\"1\"");
        var body = await GameCalls.ReadJsonAsync(response);
        var after = await GameCalls.GetSessionAsync(host, id);

        // Assert
        Assert.Equal(HttpStatusCode.PreconditionFailed, response.StatusCode);
        Assert.Equal("STALE_VERSION", body["code"]!.GetValue<string>());
        Assert.True(JsonNode.DeepEquals(before, after));
    }

    [Fact]
    public async Task Current_If_Match_on_a_completed_game_is_409_GAME_COMPLETE()
    {
        // Arrange
        await using var host = await SplitHost.StartAsync();
        var id = await GameCalls.CreateSessionAsync(host, GameCalls.ReferenceBoardId);
        await GameCalls.PlayAcceptedMovesAsync(host, id, winningMoves);

        // Act: the version is current, so the rules decide.
        using var response = await MoveAfterWinAsync(host, id, "\"4\"");
        var body = await GameCalls.ReadJsonAsync(response);

        // Assert
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("GAME_COMPLETE", body["code"]!.GetValue<string>());
    }
}
