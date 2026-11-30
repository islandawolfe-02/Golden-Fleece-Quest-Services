// Agent-assisted test for criterion 2: the facilitator approved an agent-written test (owner-reported, 2026-11-29); reviewed by the owner 2026-11-29; changed 2026-11-29 for the owner's crash rule (D6), moved to the reference board; re-reviewed and approved by the owner 2026-11-30.
using System.Net;
using System.Text.Json.Nodes;
using Xunit;

namespace Academy.Api.Tests;

public class WallMoveRejectionTests
{
    [Fact]
    public async Task Wall_move_on_reference_board_is_409_ILLEGAL_ACTION_and_GET_is_unchanged()
    {
        // Arrange: the reference board (wall at (1,1)), one accepted move East to (1,0), then an independent GET.
        // Generated boards no longer refuse a wall move (D6: it wrecks the voyage), so criterion 2 is shown here.
        await using var host = await SplitHost.StartAsync();
        var id = await GameCalls.CreateSessionAsync(host, GameCalls.ReferenceBoardId);
        await GameCalls.PlayAcceptedMovesAsync(host, id, ["east"]);
        var before = await GameCalls.GetSessionAsync(host, id);

        // Act: move South into the wall, then take a second independent GET.
        using var response = await GameCalls.MoveAsync(host, id, "south", requestId: "req-wall-move");
        var body = await GameCalls.ReadJsonAsync(response);
        var after = await GameCalls.GetSessionAsync(host, id);

        // Assert: the player stood at (1,0) (literal), the move was refused, and every state field is unchanged.
        Assert.Equal(1, before["state"]!["position"]!["x"]!.GetValue<int>());
        Assert.Equal(0, before["state"]!["position"]!["y"]!.GetValue<int>());
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("ILLEGAL_ACTION", body["code"]!.GetValue<string>());
        Assert.Equal("req-wall-move", body["requestId"]!.GetValue<string>());
        Assert.True(JsonNode.DeepEquals(before, after));
    }
}
