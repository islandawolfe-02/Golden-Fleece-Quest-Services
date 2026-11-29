using Xunit;

namespace Academy.Rules.Tests;

/// <summary>
/// Step 20 (mutation testing): the edges of the supplied rules that the shared fixtures do not reach, found as surviving mutants:
/// the north step, the first row and column, the far edges, a null or non-move action, a board with more than one wall, and a win that
/// needs every treasure. The expected cells and reasons are written out by hand from the rules (north = y - 1, east = x + 1).
/// </summary>
public class RuleBoundaryTests
{
    private const int boardSize = 3;
    private const int startingMoves = 10;

    // A 3 by 3 board with the start in the corner and the exit in the opposite corner; the walls and treasures vary per test.
    private static Board BoardWith(IReadOnlyList<Position> walls, IReadOnlyList<Treasure> treasures)
    {
        return new Board("test", "Test", boardSize, boardSize, new Position(0, 0), walls, treasures, new Position(2, 2), 20);
    }

    private static Board EmptyBoard()
    {
        return BoardWith([], []);
    }

    private static GameState PlayingAt(int x, int y, IReadOnlyList<string>? collected = null)
    {
        return new GameState(new Position(x, y), startingMoves, 0, collected ?? [], "playing");
    }

    [Fact]
    public void North_from_the_middle_goes_up_one_row()
    {
        // Arrange
        var state = PlayingAt(1, 1);

        // Act
        var result = Rules.EvaluateMove(EmptyBoard(), state, new MoveAction("move", "north"));

        // Assert
        Assert.True(result.Accepted);
        Assert.Equal(new Position(1, 0), result.State.Position);
    }

    [Fact]
    public void West_into_the_first_column_is_accepted()
    {
        // Arrange
        var state = PlayingAt(1, 0);

        // Act
        var result = Rules.EvaluateMove(EmptyBoard(), state, new MoveAction("move", "west"));

        // Assert
        Assert.True(result.Accepted);
        Assert.Equal(new Position(0, 0), result.State.Position);
    }

    [Fact]
    public void North_into_the_first_row_is_accepted()
    {
        // Arrange
        var state = PlayingAt(0, 1);

        // Act
        var result = Rules.EvaluateMove(EmptyBoard(), state, new MoveAction("move", "north"));

        // Assert
        Assert.True(result.Accepted);
        Assert.Equal(new Position(0, 0), result.State.Position);
    }

    [Fact]
    public void East_off_the_last_column_is_rejected_as_EDGE_and_the_state_is_unchanged()
    {
        // Arrange
        var state = PlayingAt(2, 0);

        // Act
        var result = Rules.EvaluateMove(EmptyBoard(), state, new MoveAction("move", "east"));

        // Assert
        Assert.False(result.Accepted);
        Assert.Equal("EDGE", result.Reason);
        Assert.Equal(state, result.State);
    }

    [Fact]
    public void South_off_the_last_row_is_rejected_as_EDGE_and_the_state_is_unchanged()
    {
        // Arrange
        var state = PlayingAt(0, 2);

        // Act
        var result = Rules.EvaluateMove(EmptyBoard(), state, new MoveAction("move", "south"));

        // Assert
        Assert.False(result.Accepted);
        Assert.Equal("EDGE", result.Reason);
        Assert.Equal(state, result.State);
    }

    [Fact]
    public void A_null_action_is_rejected_as_INVALID_ACTION()
    {
        // Arrange
        var state = PlayingAt(0, 0);

        // Act
        var result = Rules.EvaluateMove(EmptyBoard(), state, null);

        // Assert
        Assert.False(result.Accepted);
        Assert.Equal("INVALID_ACTION", result.Reason);
    }

    [Fact]
    public void An_action_type_other_than_move_is_rejected_even_with_a_valid_direction()
    {
        // Arrange
        var state = PlayingAt(0, 0);

        // Act
        var result = Rules.EvaluateMove(EmptyBoard(), state, new MoveAction("jump", "east"));

        // Assert
        Assert.False(result.Accepted);
        Assert.Equal("INVALID_ACTION", result.Reason);
        Assert.Equal(state, result.State);
    }

    [Fact]
    public void A_move_into_any_one_of_several_walls_is_rejected_as_WALL()
    {
        // Arrange: two walls, and the move goes into the second one only.
        var board = BoardWith([new Position(1, 1), new Position(2, 1)], []);
        var state = PlayingAt(2, 0);

        // Act
        var result = Rules.EvaluateMove(board, state, new MoveAction("move", "south"));

        // Assert
        Assert.False(result.Accepted);
        Assert.Equal("WALL", result.Reason);
        Assert.Equal(state, result.State);
    }

    [Fact]
    public void Reaching_the_exit_with_one_treasure_still_missing_is_not_a_win()
    {
        // Arrange: t1 is collected, t2 is not, and the move reaches the exit.
        var board = BoardWith([], [new Treasure("t1", 1, 0, 10), new Treasure("t2", 0, 2, 10)]);
        var state = PlayingAt(2, 1, ["t1"]);

        // Act
        var result = Rules.EvaluateMove(board, state, new MoveAction("move", "south"));

        // Assert
        Assert.True(result.Accepted);
        Assert.Equal(new Position(2, 2), result.State.Position);
        Assert.Equal("playing", result.State.Status);
    }
}
