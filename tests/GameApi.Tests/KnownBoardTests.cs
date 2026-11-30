using Academy.Rules;
using Xunit;

namespace Academy.Api.Tests;

/// <summary>
/// Step 8 helper checks: the facts in <see cref="KnownBoard"/> are proved against the real generator and the real
/// rules, so the agent-assisted wall test can trust them. Expected values are the literals written in KnownBoard.
/// </summary>
public class KnownBoardTests
{
    private static readonly GameRules rules = new();

    private static GameState Walk(Board board, GameState from, IEnumerable<string> directions)
    {
        var state = from;
        foreach (var direction in directions)
        {
            var result = rules.Apply(board, state, new MoveAction("move", direction));
            Assert.True(result.Accepted, $"{direction} was rejected: {result.Reason}");
            state = result.State;
        }

        return state;
    }

    [Fact]
    public void Seed_42_board_has_the_wall_cell_and_free_cells_above_it()
    {
        // Arrange / Act
        var board = KnownBoard.Generate();

        // Assert
        Assert.Contains(KnownBoard.WallCell, board.Walls);
        Assert.Equal(30, board.InitialMoves);
        Assert.Equal(KnownBoard.InitialMoves, board.InitialMoves);
        foreach (var cell in new[] { new Position(0, 1), new Position(0, 2) })
        {
            Assert.DoesNotContain(cell, board.Walls);
            Assert.DoesNotContain(board.Treasures, treasure => treasure.X == cell.X && treasure.Y == cell.Y);
        }
    }

    [Fact]
    public void Moves_next_to_the_wall_end_at_0_2_and_the_next_move_south_is_rejected_as_a_wall()
    {
        // Arrange
        var board = KnownBoard.Generate();
        var start = rules.Start(board);

        // Act
        var beside = Walk(board, start, KnownBoard.MovesNextToWall);
        var intoWall = rules.Apply(board, beside, new MoveAction("move", KnownBoard.DirectionIntoWall));

        // Assert
        Assert.Equal(new Position(0, 2), beside.Position);
        Assert.False(intoWall.Accepted);
        Assert.Equal("ILLEGAL_ACTION", intoWall.Reason);
        Assert.Equal(beside.Position, intoWall.State.Position);
        Assert.Equal(28, intoWall.State.MovesRemaining);
        Assert.Equal(0, intoWall.State.Score);
    }

    [Fact]
    public void Winning_moves_win_with_score_30_and_16_moves_left()
    {
        // Arrange
        var board = KnownBoard.Generate();

        // Act
        var finalState = Walk(board, rules.Start(board), KnownBoard.WinningMoves);

        // Assert
        Assert.Equal("won", finalState.Status);
        Assert.Equal(30, finalState.Score);
        Assert.Equal(16, finalState.MovesRemaining);
        Assert.Equal(new Position(6, 6), finalState.Position);
    }
}
