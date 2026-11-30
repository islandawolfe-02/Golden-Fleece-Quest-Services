using Academy.Boards;
using Academy.Rules;
using Academy.Shared;
using Xunit;

namespace Academy.Boards.Tests;

/// <summary>Step 6: walking distances (BFS), the shortest route through every treasure and the exit, and the budget.</summary>
public class RouteCalculatorTests
{
    [Fact]
    public void Route_on_a_small_known_board_equals_the_hand_computed_value()
    {
        // Worked out by hand in BoardTestData.Known: order t1 then t2 is 3 + 5 + 3 = 11, the other order is 6 + 5 + 4 = 15.
        var route = RouteCalculator.ShortestRoute(BoardTestData.Known(0));

        Assert.Equal(11, route);
    }

    [Fact]
    public void Route_on_the_reference_board_is_four_moves()
    {
        // Start (0,0) to the treasure (2,0) is 2 moves and the treasure to the exit (2,2) is 2 moves; the wall (1,1) is not in the way.
        var route = RouteCalculator.ShortestRoute(ReferenceBoard.Value);

        Assert.Equal(4, route);
    }

    [Fact]
    public void Route_with_no_treasures_is_the_distance_from_start_to_exit()
    {
        // Known board without treasures: start (0,0) along the top to (2,0) is 2, down to (2,2) is 2, right to (3,2) is 1.
        var board = BoardTestData.Known(0) with { Treasures = [] };

        var route = RouteCalculator.ShortestRoute(board);

        Assert.Equal(5, route);
    }

    [Fact]
    public void Route_is_null_when_a_treasure_cannot_be_reached()
    {
        var route = RouteCalculator.ShortestRoute(BoardTestData.TreasureBoxedIn());

        Assert.Null(route);
    }

    [Fact]
    public void Route_is_null_when_the_exit_cannot_be_reached()
    {
        var route = RouteCalculator.ShortestRoute(BoardTestData.ExitBoxedIn());

        Assert.Null(route);
    }

    [Fact]
    public void Budget_of_a_board_with_a_short_route_is_exactly_the_minimum_of_30()
    {
        // Shortest route 11 + 10 extra = 21, below the floor.
        var budget = RouteCalculator.MoveBudget(BoardTestData.Known(0));

        Assert.Equal(30, budget);
    }

    [Fact]
    public void Budget_of_a_board_with_a_long_route_is_the_shortest_route_plus_10()
    {
        // Worked by hand: treasures at (6,0) and (0,6) are 12 apart, start to the first is 6 and the exit from the
        // second is 6, so the shortest route is 24 (the third treasure at (6,3) lies on the way); 24 + 10 = 34, above the floor.
        var board = new Board("long", "Long", 7, 7, new Position(0, 0), [],
            [new Treasure("t1", 6, 0, 10), new Treasure("t2", 0, 6, 10), new Treasure("t3", 6, 3, 10)], new Position(6, 6), InitialMoves: 1);

        Assert.Equal(34, RouteCalculator.MoveBudget(board));
    }

    [Fact]
    public void Reference_board_keeps_its_supplied_budget_of_6()
    {
        Assert.Equal(6, ReferenceBoard.Value.InitialMoves);
    }

    [Fact]
    public void Budget_is_null_when_there_is_no_route()
    {
        var budget = RouteCalculator.MoveBudget(BoardTestData.ExitBoxedIn());

        Assert.Null(budget);
    }

    [Fact]
    public void Distance_to_an_unreachable_cell_is_null_not_minus_one()
    {
        // The wall column x=1 splits the 3 by 3 board: (2,0) is on the far side of the walls from the start.
        var grid = new BoardGrid(BoardTestData.SealedColumn());

        var distances = grid.DistancesFrom(new Position(0, 0));

        Assert.Null(distances[2, 0]);
    }

    [Fact]
    public void Distance_to_a_reachable_cell_counts_the_moves_and_the_start_is_zero()
    {
        // Same board: (0,2) is straight down from the start, 2 moves.
        var grid = new BoardGrid(BoardTestData.SealedColumn());

        var distances = grid.DistancesFrom(new Position(0, 0));

        Assert.Equal(0, distances[0, 0]);
        Assert.Equal(2, distances[0, 2]);
    }

    [Fact]
    public void Distance_to_a_wall_is_null()
    {
        var grid = new BoardGrid(BoardTestData.SealedColumn());

        var distances = grid.DistancesFrom(new Position(0, 0));

        Assert.Null(distances[1, 1]);
    }

    [Fact]
    public void Distance_goes_round_a_wall_instead_of_through_it()
    {
        // Known board: (0,2) is only 2 cells below the start, but the walls (0,1) and (1,1) are in the way.
        // The path is (0,0) (1,0) (2,0) (2,1) (2,2) (1,2) (0,2): 6 moves.
        var grid = new BoardGrid(BoardTestData.Known(0));

        var distances = grid.DistancesFrom(new Position(0, 0));

        Assert.Equal(6, distances[0, 2]);
    }

    [Fact]
    public void Treasure_orders_table_has_factorial_of_TreasureCount_entries()
    {
        // 3 treasures: 3 x 2 x 1 = 6 orders. The route search is brute force, so this guards its size (ADR 0010).
        var orders = TreasureOrders.For(BoardConstants.TreasureCount);

        Assert.Equal(6, orders.Count);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(3, 6)]
    public void Treasure_orders_table_has_factorial_entries_for_each_supported_count(int treasureCount, int expectedOrders)
    {
        var orders = TreasureOrders.For(treasureCount);

        Assert.Equal(expectedOrders, orders.Count);
    }

    [Fact]
    public void Treasure_orders_are_all_different_and_each_uses_every_treasure_once()
    {
        var orders = TreasureOrders.For(3);

        var asText = orders.Select(order => string.Join(",", order)).ToList();
        Assert.Equal(asText.Count, asText.Distinct().Count());
        foreach (var order in orders)
        {
            Assert.Equal([0, 1, 2], order.OrderBy(index => index).ToArray());
        }
    }

    [Fact]
    public void Treasure_orders_for_more_treasures_than_the_search_supports_is_an_error()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => TreasureOrders.For(4));
    }

    [Fact]
    public void Board_constants_are_the_adr_values()
    {
        Assert.Equal(7, BoardConstants.BoardSize);
        Assert.Equal(3, BoardConstants.TreasureCount);
        Assert.Equal(10, BoardConstants.WallCount);
        Assert.Equal(10, BoardConstants.ExtraMovesAllowed);
        Assert.Equal(30, BoardConstants.MinimumMoveBudget);
        Assert.Equal(new Position(0, 0), BoardConstants.Start);
        Assert.Equal(new Position(6, 6), BoardConstants.Exit);
    }

    [Fact]
    public void Route_is_null_for_a_start_outside_the_grid_instead_of_throwing()
    {
        var board = BoardTestData.Known(0) with { Start = new Position(-1, 0) };

        Assert.Null(RouteCalculator.ShortestRoute(board));
    }

    [Fact]
    public void Route_is_null_for_an_exit_outside_the_grid_instead_of_throwing()
    {
        var board = BoardTestData.Known(0) with { Exit = new Position(4, 2) };

        Assert.Null(RouteCalculator.ShortestRoute(board));
    }

    [Fact]
    public void Route_is_null_for_a_treasure_outside_the_grid_instead_of_throwing()
    {
        var board = BoardTestData.Known(0) with { Treasures = [new Treasure("t1", 3, 0, 10), new Treasure("t2", 0, 3, 10)] };

        Assert.Null(RouteCalculator.ShortestRoute(board));
    }

    [Fact]
    public void Route_and_budget_are_null_for_more_treasures_than_the_orders_table_supports()
    {
        var board = BoardTestData.Known(0) with
        {
            Treasures = [new Treasure("t1", 3, 0, 10), new Treasure("t2", 0, 2, 10), new Treasure("t3", 2, 0, 10), new Treasure("t4", 2, 2, 10)],
        };

        Assert.Null(RouteCalculator.ShortestRoute(board));
        Assert.Null(RouteCalculator.MoveBudget(board));
    }
}
