using Academy.Rules;
using Xunit;

namespace Academy.Boards.Tests;

/// <summary>
/// Step 20 (mutation testing): cases the first tests did not reach. Walking distances that need a step north, a start that is not
/// a place to stand, and the edge of the treasure limit (3 are allowed, 4 are not). Expected numbers are worked out on paper.
/// </summary>
public class BoardGridAndLimitsTests
{
    // A corridor of 5 cells with no walls: start (0,0), three treasures in a row and the exit at the far end.
    //   x=0 S   x=1 t1   x=2 t2   x=3 t3   x=4 E
    private static Board Corridor(IReadOnlyList<Treasure> treasures)
    {
        return new Board("corridor", "Corridor", 5, 1, new Position(0, 0), [], treasures, new Position(4, 0), 20);
    }

    private static readonly Treasure[] threeInARow = [new Treasure("t1", 1, 0, 10), new Treasure("t2", 2, 0, 10), new Treasure("t3", 3, 0, 10)];

    [Fact]
    public void Distance_from_the_exit_to_a_treasure_on_the_top_row_needs_a_step_north()
    {
        // Arrange: on the known board the exit (3,2) reaches t1 (3,0) only through the gap (2,1): west, north, north, east = 4 moves.
        var grid = new BoardGrid(BoardTestData.Known(0));

        // Act
        var distances = grid.DistancesFrom(new Position(3, 2));

        // Assert
        Assert.Equal(4, distances[3, 0]);
        Assert.Equal(1, distances[2, 2]);
        Assert.Equal(2, distances[2, 1]);
        Assert.Equal(3, distances[2, 0]);
    }

    [Fact]
    public void Distance_from_a_wall_reaches_nothing()
    {
        // Arrange: (1,1) is a wall on the known board.
        var grid = new BoardGrid(BoardTestData.Known(0));

        // Act
        var distances = grid.DistancesFrom(new Position(1, 1));

        // Assert: not even the wall itself has a distance.
        Assert.All(distances.Cast<int?>(), distance => Assert.Null(distance));
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(0, -1)]
    [InlineData(4, 0)]
    [InlineData(0, 3)]
    public void Distance_from_outside_the_grid_reaches_nothing(int x, int y)
    {
        // Arrange: the known board is 4 wide and 3 high.
        var grid = new BoardGrid(BoardTestData.Known(0));

        // Act
        var distances = grid.DistancesFrom(new Position(x, y));

        // Assert
        Assert.All(distances.Cast<int?>(), distance => Assert.Null(distance));
    }

    [Fact]
    public void Three_treasures_are_allowed_and_the_corridor_is_a_valid_board()
    {
        // Act
        var problems = BoardValidator.Check(Corridor(threeInARow));

        // Assert: exactly the limit is fine.
        Assert.Empty(problems);
    }

    [Fact]
    public void Four_treasures_are_too_many()
    {
        // Arrange
        var four = new Treasure[] { new("t1", 1, 0, 10), new("t2", 2, 0, 10), new("t3", 3, 0, 10), new("t4", 0, 0, 10) };

        // Act
        var problems = BoardValidator.Check(Corridor(four));

        // Assert: only the count is reported (the fourth treasure also sits on the start, which is checked too).
        Assert.Contains(BoardValidator.TooManyTreasures, problems);
    }

    [Fact]
    public void The_route_through_three_treasures_in_a_row_is_the_length_of_the_corridor()
    {
        // The route walks 0 to 4 once: 4 moves, whatever the order the treasures are picked (the best order is first to last).
        Assert.Equal(4, RouteCalculator.ShortestRoute(Corridor(threeInARow)));
    }

    [Fact]
    public void The_route_with_four_treasures_does_not_exist()
    {
        // Four treasures are beyond the table of orders, so there is no answer (null), the same as an unreachable cell.
        var four = new Treasure[] { new("t1", 1, 0, 10), new("t2", 2, 0, 10), new("t3", 3, 0, 10), new("t4", 3, 0, 10) };

        Assert.Null(RouteCalculator.ShortestRoute(Corridor(four)));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(4)]
    public void Orders_for_a_count_outside_0_to_3_are_refused_and_the_message_names_the_range(int count)
    {
        // Act
        var failure = Assert.Throws<ArgumentOutOfRangeException>(() => TreasureOrders.For(count));

        // Assert
        Assert.Contains("0 to 3 treasures", failure.Message);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(3, 6)]
    public void The_number_of_orders_is_the_factorial_of_the_treasure_count(int count, int expectedOrders)
    {
        Assert.Equal(expectedOrders, TreasureOrders.For(count).Count);
    }
}
