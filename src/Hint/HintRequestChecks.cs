using Academy.Shared;

namespace Academy.Hint;

/// <summary>
/// The guard clauses at the trust boundary of the hint service. JSON reading does not enforce non-null fields, so
/// every field the rules will touch is checked here before the advisor runs.
/// </summary>
public static class HintRequestChecks
{
    /// <summary>True when the request has a board and a state with every field the rules read.</summary>
    public static bool IsValid(HintRequest? request)
    {
        if (request is null || request.Board is null || request.State is null)
        {
            return false;
        }

        var board = request.Board;
        var state = request.State;
        if (board.Width <= 0 || board.Height <= 0 || board.Start is null || board.Exit is null)
        {
            return false;
        }

        if (board.Walls is null || board.Walls.Any(wall => wall is null))
        {
            return false;
        }

        if (board.Treasures is null || board.Treasures.Any(treasure => treasure is null))
        {
            return false;
        }

        return state.Position is not null && state.Collected is not null && state.Status is not null;
    }
}
