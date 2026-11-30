using Academy.Rules;

namespace Academy.Boards;

/// <summary>
/// The shortest way to collect every treasure and then reach the exit, and the move budget built from it.
/// Pure: no I/O, clock or randomness. A cell outside the grid, or more treasures than
/// TreasureOrders.MaxSupportedCount, gives null (no route), the same as an unreachable cell.
/// </summary>
public static class RouteCalculator
{
    /// <summary>
    /// The fewest moves from the start through all treasures (best of every order) to the exit,
    /// or null when some treasure or the exit cannot be reached.
    /// </summary>
    public static int? ShortestRoute(Board board)
    {
        // A caller other than the validator (the board generator) gets null, not an exception, for a board that cannot be searched.
        if (!CanBeSearched(board))
        {
            return null;
        }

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

    /// <summary>The larger of (shortest route + ExtraMovesAllowed) and MinimumMoveBudget, or null when the board has no route.</summary>
    public static int? MoveBudget(Board board)
    {
        var route = ShortestRoute(board);
        if (route is null)
        {
            return null;
        }

        return Math.Max(route.Value + BoardConstants.ExtraMovesAllowed, BoardConstants.MinimumMoveBudget);
    }

    // True when the start, the exit and every treasure are inside the grid and the orders table covers the treasure count.
    private static bool CanBeSearched(Board board)
    {
        if (board.Treasures.Count > TreasureOrders.MaxSupportedCount)
        {
            return false;
        }

        var grid = new BoardGrid(board);
        if (!grid.IsInside(board.Start) || !grid.IsInside(board.Exit))
        {
            return false;
        }

        foreach (var treasure in board.Treasures)
        {
            if (!grid.IsInside(new Position(treasure.X, treasure.Y)))
            {
                return false;
            }
        }

        return true;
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
