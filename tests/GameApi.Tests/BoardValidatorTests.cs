using Academy.Api.Boards;
using Academy.Rules;
using Academy.Shared;
using Xunit;

namespace Academy.Api.Tests;

/// <summary>
/// Step 6 (ADR 0008): one failing fixture per board rule. Each rejected board breaks exactly one rule, so the answer
/// must name exactly that rule. The boards are in BoardTestData and are worked out by hand.
/// </summary>
public class BoardValidatorTests
{
    private static void AssertOnlyProblem(string expectedProblem, Board board)
    {
        var problems = BoardValidator.Check(board);

        Assert.Equal([expectedProblem], problems);
    }

    [Fact]
    public void Validator_accepts_the_known_board_when_the_budget_equals_the_shortest_route()
    {
        var problems = BoardValidator.Check(BoardTestData.Known(BoardTestData.KnownShortestRoute));

        Assert.Empty(problems);
    }

    [Fact]
    public void Validator_accepts_the_reference_board()
    {
        var problems = BoardValidator.Check(ReferenceBoard.Value);

        Assert.Empty(problems);
    }

    [Fact]
    public void Validator_rejects_exit_on_a_wall()
    {
        var board = BoardTestData.Known(11) with { Exit = new Position(0, 1) };

        AssertOnlyProblem(BoardValidator.ExitOnWall, board);
    }

    [Fact]
    public void Validator_rejects_start_on_a_wall()
    {
        var board = BoardTestData.Known(11) with { Start = new Position(1, 1) };

        AssertOnlyProblem(BoardValidator.StartOnWall, board);
    }

    [Fact]
    public void Validator_rejects_treasure_on_a_wall()
    {
        var board = BoardTestData.Known(11) with { Treasures = [new Treasure("t1", 1, 1, 10)] };

        AssertOnlyProblem(BoardValidator.TreasureOnWall, board);
    }

    [Fact]
    public void Validator_rejects_treasure_outside_the_grid()
    {
        var board = BoardTestData.Known(11) with { Treasures = [new Treasure("t1", 4, 0, 10)] };

        AssertOnlyProblem(BoardValidator.TreasureOutsideGrid, board);
    }

    [Fact]
    public void Validator_rejects_unreachable_treasure()
    {
        AssertOnlyProblem(BoardValidator.TreasureUnreachable, BoardTestData.TreasureBoxedIn());
    }

    [Fact]
    public void Validator_rejects_unreachable_exit()
    {
        AssertOnlyProblem(BoardValidator.ExitUnreachable, BoardTestData.ExitBoxedIn());
    }

    [Fact]
    public void Validator_rejects_budget_one_move_below_shortest_route()
    {
        var board = BoardTestData.Known(BoardTestData.KnownShortestRoute - 1);

        AssertOnlyProblem(BoardValidator.BudgetBelowShortestRoute, board);
    }

    [Fact]
    public void Validator_rejects_more_walls_than_allowed()
    {
        AssertOnlyProblem(BoardValidator.TooManyWalls, BoardTestData.ElevenWalls());
    }

    [Fact]
    public void Validator_accepts_exactly_the_allowed_number_of_walls()
    {
        var elevenWalls = BoardTestData.ElevenWalls();
        var tenWalls = elevenWalls with { Walls = elevenWalls.Walls.Take(10).ToList() };

        var problems = BoardValidator.Check(tenWalls);

        Assert.Empty(problems);
    }

    [Fact]
    public void Validator_rejects_more_treasures_than_the_route_search_supports()
    {
        var board = BoardTestData.Known(40) with
        {
            Treasures = [new Treasure("t1", 3, 0, 10), new Treasure("t2", 0, 2, 10), new Treasure("t3", 2, 0, 10), new Treasure("t4", 2, 2, 10)],
        };

        AssertOnlyProblem(BoardValidator.TooManyTreasures, board);
    }

    [Fact]
    public void Validator_rejects_start_outside_the_grid()
    {
        var board = BoardTestData.Known(11) with { Start = new Position(4, 0) };

        AssertOnlyProblem(BoardValidator.StartOutsideGrid, board);
    }

    [Fact]
    public void Validator_rejects_exit_outside_the_grid()
    {
        var board = BoardTestData.Known(11) with { Exit = new Position(0, 3) };

        AssertOnlyProblem(BoardValidator.ExitOutsideGrid, board);
    }

    [Theory]
    [InlineData(0, 3)]
    [InlineData(4, 0)]
    [InlineData(-1, 3)]
    public void Validator_rejects_a_grid_size_that_is_not_positive(int width, int height)
    {
        var board = BoardTestData.Known(11) with { Width = width, Height = height };

        AssertOnlyProblem(BoardValidator.SizeNotPositive, board);
    }

    [Fact]
    public void Validator_rejects_start_and_exit_in_the_same_cell()
    {
        var board = BoardTestData.Known(11) with { Exit = new Position(0, 0) };

        AssertOnlyProblem(BoardValidator.StartIsExit, board);
    }

    [Fact]
    public void Validator_rejects_a_treasure_on_the_start()
    {
        var board = BoardTestData.Known(11) with { Treasures = [new Treasure("t1", 0, 0, 10), new Treasure("t2", 0, 2, 10)] };

        AssertOnlyProblem(BoardValidator.TreasureOnStart, board);
    }

    [Fact]
    public void Validator_rejects_a_treasure_on_the_exit()
    {
        var board = BoardTestData.Known(11) with { Treasures = [new Treasure("t1", 3, 0, 10), new Treasure("t2", 3, 2, 10)] };

        AssertOnlyProblem(BoardValidator.TreasureOnExit, board);
    }

    [Fact]
    public void Validator_rejects_two_treasures_in_one_cell()
    {
        var board = BoardTestData.Known(11) with { Treasures = [new Treasure("t1", 3, 0, 10), new Treasure("t2", 3, 0, 10)] };

        AssertOnlyProblem(BoardValidator.DuplicateTreasure, board);
    }

    [Fact]
    public void Validator_rejects_the_same_wall_listed_twice()
    {
        var known = BoardTestData.Known(11);
        var board = known with { Walls = [.. known.Walls, new Position(0, 1)] };

        AssertOnlyProblem(BoardValidator.DuplicateWall, board);
    }

    [Theory]
    [InlineData(8, 3)]
    [InlineData(4, 8)]
    public void Validator_rejects_a_grid_larger_than_the_board_size(int width, int height)
    {
        var board = BoardTestData.Known(11) with { Width = width, Height = height };

        AssertOnlyProblem(BoardValidator.SizeTooLarge, board);
    }

    [Fact]
    public void Validator_accepts_a_grid_exactly_as_large_as_the_board_size()
    {
        // 7 by 7 with no walls and no treasures: the exit (6,6) is 12 moves from the start.
        var board = new Board("full-size", "Full size", 7, 7, new Position(0, 0), [], [], new Position(6, 6), 12);

        Assert.Empty(BoardValidator.Check(board));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-10)]
    public void Validator_rejects_a_treasure_worth_nothing_or_less(int value)
    {
        var board = BoardTestData.Known(11) with { Treasures = [new Treasure("t1", 3, 0, value), new Treasure("t2", 0, 2, 10)] };

        AssertOnlyProblem(BoardValidator.TreasureValueNotPositive, board);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Validator_rejects_a_budget_that_is_not_positive(int initialMoves)
    {
        AssertOnlyProblem(BoardValidator.InitialMovesNotPositive, BoardTestData.Known(initialMoves));
    }
}
