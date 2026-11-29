using Academy.Boards;
using Academy.Rules;
using Academy.Shared;

namespace Academy.Hint;

/// <summary>
/// The guard clauses at the trust boundary of the hint service. JSON reading does not enforce non-null fields, and the
/// caller is not trusted to send a sane board, so the request is checked against the same board rules as the session-store
/// (BoardChecks, BoardValidator and the numbers in BoardConstants) before the advisor runs. Pure: no I/O.
/// </summary>
public static class HintRequestChecks
{
    /// <summary>
    /// True when the request has a complete board of at most 7 by 7 with at most 10 walls and 3 treasures, a start, an exit,
    /// walls and treasures on the grid, a start and exit that are not walls, a state that fits the board (on the grid, not on
    /// a wall) with no more collected ids than treasures, and a version that is not negative.
    /// </summary>
    public static bool IsValid(HintRequest? request)
    {
        if (request is null || request.Board is null || request.State is null || request.StateVersion < 0)
        {
            return false;
        }

        return IsAcceptableBoard(request.Board) && IsAcceptableState(request.Board, request.State);
    }

    private static bool IsAcceptableBoard(Board board)
    {
        if (!BoardChecks.IsWellFormed(board))
        {
            return false;
        }

        // The caps come first, so the loops below never run over a huge list.
        if (board.Width > BoardConstants.BoardSize || board.Height > BoardConstants.BoardSize
            || board.Walls.Count > BoardConstants.WallCount
            || board.Treasures.Count > TreasureOrders.MaxSupportedCount)
        {
            return false;
        }

        // The validator does not look at walls outside the grid, so they are checked here before it searches the grid.
        foreach (var wall in board.Walls)
        {
            if (!BoardChecks.IsOnGrid(board, wall))
            {
                return false;
            }
        }

        // Step 16a: the same rules as the session-store (start, exit and treasures on open cells, nothing overlapping,
        // no duplicate walls or treasures, everything reachable, a budget the shortest route fits in).
        return BoardValidator.Check(board).Count == 0 && HasUniqueTreasureIds(board);
    }

    // The validator compares treasure cells; two treasures on different cells may still share an id, which would make "collected" ambiguous.
    private static bool HasUniqueTreasureIds(Board board)
    {
        var seen = new HashSet<string>();
        foreach (var treasure in board.Treasures)
        {
            if (!seen.Add(treasure.Id))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsAcceptableState(Board board, GameState state)
    {
        if (state.Position is null || state.Collected is null || state.Status is null)
        {
            return false;
        }

        // A player cannot have collected more than the board holds (this also stops a long list of repeated ids).
        if (state.Collected.Count > board.Treasures.Count)
        {
            return false;
        }

        // The same treasure cannot be collected twice.
        if (new HashSet<string>(state.Collected).Count != state.Collected.Count)
        {
            return false;
        }

        return BoardChecks.StateFitsBoard(board, state);
    }
}
