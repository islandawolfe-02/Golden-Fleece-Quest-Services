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
}
