// Agent-assisted test for criterion 2: the facilitator approved an agent-written test (owner-reported, 2026-11-29); reviewed by the owner.
using System.Net;
using System.Text.Json.Nodes;
using Xunit;

namespace Academy.Api.Tests;

public class WallMoveRejectionTests
{
    [Fact]
    public async Task Wall_move_on_generated_board_is_409_ILLEGAL_ACTION_and_GET_is_unchanged()
    {
        // Arrange: the known board (seed 42), two accepted moves to stand next to the wall, then an independent GET.
        var seeds = new FixedSeedSource(KnownBoard.Seed);
        await using var host = await SplitHost.StartAsync(null, seeds);
        var id = await GameCalls.CreateSessionAsync(host, GameCalls.RandomBoardId);
        await GameCalls.PlayAcceptedMovesAsync(host, id, KnownBoard.MovesNextToWall);
        var before = await GameCalls.GetSessionAsync(host, id);

        // Act: move into the wall, then take a second independent GET.
        using var response = await GameCalls.MoveAsync(host, id, KnownBoard.DirectionIntoWall, requestId: "req-wall-move");
        var body = await GameCalls.ReadJsonAsync(response);
        var after = await GameCalls.GetSessionAsync(host, id);

        // Assert: the player stood at (0,2) (literal), the move was refused, and every state field is unchanged.
        Assert.Equal(0, before["state"]!["position"]!["x"]!.GetValue<int>());
        Assert.Equal(2, before["state"]!["position"]!["y"]!.GetValue<int>());
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("ILLEGAL_ACTION", body["code"]!.GetValue<string>());
        Assert.Equal("req-wall-move", body["requestId"]!.GetValue<string>());
        Assert.True(JsonNode.DeepEquals(before, after));
    }
}
