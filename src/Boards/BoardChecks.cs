using Academy.Rules;

namespace Academy.Boards;

/// <summary>
/// Shape checks on a board and on a state, made where the data enters a service (the session-store and the hint service; JSON reading does not enforce
/// non-null fields). Pure: no I/O.
/// The shape and the numeric bounds are checked here; whether the walls, treasures and exit make a winnable board is
/// the BoardValidator's job, which the create route runs after these checks. The score is only checked
/// to be at least 0.
/// </summary>
public static class BoardChecks
{
    /// <summary>True when every part of the board is present and its sizes are positive.</summary>
    public static bool IsWellFormed(Board? board)
    {
        if (board is null || board.Id is null || board.Name is null)
        {
            return false;
        }

        if (board.Start is null || board.Exit is null || board.Walls is null || board.Treasures is null)
        {
            return false;
        }

        if (board.Width <= 0 || board.Height <= 0 || board.InitialMoves <= 0)
        {
            return false;
        }

        foreach (var wall in board.Walls)
        {
            if (wall is null)
            {
                return false;
            }
        }

        foreach (var treasure in board.Treasures)
        {
            if (treasure is null || treasure.Id is null)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>True when the cell is inside the board's width and height (a wall or an occupied cell is not looked at).</summary>
    public static bool IsOnGrid(Board board, Position cell)
    {
        return cell.X >= 0 && cell.X < board.Width && cell.Y >= 0 && cell.Y < board.Height;
    }

    /// <summary>True when the position and collected list are present, the collected ids are treasures of the board, the position is on the grid and not on a wall, the moves left are 0 to InitialMoves and the score is not negative.</summary>
    public static bool StateFitsBoard(Board board, GameState state)
    {
        if (state.Position is null || state.Collected is null)
        {
            return false;
        }

        // A collected id must name a treasure of this board, so a state cannot claim a treasure that does not exist.
        foreach (var collectedId in state.Collected)
        {
            if (!BoardHasTreasure(board, collectedId))
            {
                return false;
            }
        }

        var onGrid = IsOnGrid(board, state.Position);
        var movesInRange = state.MovesRemaining >= 0 && state.MovesRemaining <= board.InitialMoves;
        var onWall = board.Walls.Contains(state.Position);
        return onGrid && !onWall && movesInRange && state.Score >= 0;
    }

    private static bool BoardHasTreasure(Board board, string treasureId)
    {
        foreach (var treasure in board.Treasures)
        {
            if (treasure.Id == treasureId)
            {
                return true;
            }
        }

        return false;
    }
}
