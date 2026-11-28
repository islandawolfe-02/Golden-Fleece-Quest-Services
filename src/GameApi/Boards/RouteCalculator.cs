using Academy.Rules;

namespace Academy.Api.Boards;

/// <summary>
/// The shortest way to collect every treasure and then reach the exit, and the move budget built from it.
/// Pure: no I/O, clock or randomness. Precondition: the start, treasures and exit are inside the grid
/// (BoardValidator checks that first); more treasures than TreasureOrders.MaxSupportedCount is an error.
/// </summary>
public static class RouteCalculator
{
    /// <summary>
    /// The fewest moves from the start through all treasures (best of every order) to the exit,
    /// or null when some treasure or the exit cannot be reached.
    /// </summary>
    public static int? ShortestRoute(Board board)
    {
        var grid = new BoardGrid(board);
        var fromStart = grid.DistancesFrom(board.Start);

        // One search from each treasure, so each leg of a route is a table lookup.
        var fromTreasure = new List<int?[,]>();
        foreach (var treasure in board.Treasures)
        {
            fromTreasure.Add(grid.DistancesFrom(new Position(treasure.X, treasure.Y)));
        }

        int? best = null;
        foreach (var order in TreasureOrders.For(board.Treasures.Count))
        {
            var length = RouteLength(board, order, fromStart, fromTreasure);
            if (length is not null && (best is null || length < best))
            {
                best = length;
            }
        }

        return best;
    }

    /// <summary>The shortest route plus ExtraMovesAllowed, or null when the board has no route.</summary>
    public static int? MoveBudget(Board board)
    {
        var route = ShortestRoute(board);
        if (route is null)
        {
            return null;
        }

        return route.Value + BoardConstants.ExtraMovesAllowed;
    }

    // The length of one order: start to the first treasure, each treasure to the next, the last one to the exit.
    // Null as soon as any leg cannot be walked.
    private static int? RouteLength(Board board, IReadOnlyList<int> order, int?[,] fromStart, List<int?[,]> fromTreasure)
    {
        var total = 0;
        var distancesFromHere = fromStart;

        foreach (var treasureIndex in order)
        {
            var treasure = board.Treasures[treasureIndex];
            var leg = distancesFromHere[treasure.X, treasure.Y];
            if (leg is null)
            {
                return null;
            }

            total += leg.Value;
            distancesFromHere = fromTreasure[treasureIndex];
        }

        var lastLeg = distancesFromHere[board.Exit.X, board.Exit.Y];
        if (lastLeg is null)
        {
            return null;
        }

        return total + lastLeg.Value;
    }
}
