using Academy.Boards;
using Academy.Rules;
using Academy.Shared;

namespace Academy.Hint;

/// <summary>
/// The guard clauses at the trust boundary of the hint service. JSON reading does not enforce non-null fields, and the
/// caller is not trusted to send a sane board, so the request is checked against the same board rules as the session-store
/// (BoardChecks and the numbers in BoardConstants) before the advisor runs. Pure: no I/O.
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

        // The caps come first, so the cell loops below never run over a huge list.
        if (board.Width > BoardConstants.BoardSize || board.Height > BoardConstants.BoardSize
            || board.Walls.Count > BoardConstants.WallCount
            || board.Treasures.Count > TreasureOrders.MaxSupportedCount)
        {
            return false;
        }

        if (!IsOpenCell(board, board.Start) || !IsOpenCell(board, board.Exit))
        {
            return false;
        }

        foreach (var wall in board.Walls)
        {
            if (!BoardChecks.IsOnGrid(board, wall))
            {
                return false;
            }
        }

        foreach (var treasure in board.Treasures)
        {
            if (!BoardChecks.IsOnGrid(board, new Position(treasure.X, treasure.Y)))
            {
                return false;
            }
        }

        return true;
    }

    // A cell a piece can stand on: on the grid and not a wall.
    private static bool IsOpenCell(Board board, Position cell)
    {
        return BoardChecks.IsOnGrid(board, cell) && !board.Walls.Contains(cell);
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

        return BoardChecks.StateFitsBoard(board, state);
    }
}
