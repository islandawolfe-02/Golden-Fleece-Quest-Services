// Written by the owner (criterion 2). The coder provided only this scaffold and the helpers.
using Xunit;

namespace Academy.Api.Tests;

public class OwnerWrittenRejectionTests
{
    [Fact(Skip = "owner writes this test")]
    public async Task Wall_move_on_generated_board_is_409_ILLEGAL_ACTION_and_GET_is_unchanged()
    {
        // This test must prove that a move into a wall on a generated board is rejected with 409 ILLEGAL_ACTION and
        // the request id, and that an independent GET then shows every state field unchanged.

        // Arrange
        // Hint: SplitHost.StartAsync(seedSource: new FixedSeedSource(KnownBoard.Seed)); GameCalls.CreateSessionAsync(host, GameCalls.RandomBoardId);
        //       GameCalls.PlayAcceptedMovesAsync(host, id, KnownBoard.MovesNextToWall); then GameCalls.GetSessionAsync(host, id) for "before".

        // Act
        // Hint: GameCalls.MoveAsync(host, id, KnownBoard.DirectionIntoWall, requestId: "your id") (the wall is KnownBoard.WallCell);
        //       then GameCalls.GetSessionAsync(host, id) for "after".

        // Assert
        // Hint: status Conflict, body "code" == "ILLEGAL_ACTION", body "requestId" == your id (GameCalls.ReadJsonAsync);
        //       JsonNode.DeepEquals(before, after) covers every state field.
    }
}
