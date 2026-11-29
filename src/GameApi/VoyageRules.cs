using Academy.Rules;
using Academy.Shared;

namespace Academy.Api;

/// <summary>
/// P5 owned (step 21, owner decision D6): the crash rule for generated boards. The supplied rules refuse a move into a rock or
/// off the edge; on a generated board that refusal becomes a wreck: the voyage is lost, nothing else changes. The reference board
/// keeps the supplied refusal so criterion 2 can be shown there. Pure: no HTTP, no storage. The supplied Rules are not edited.
/// </summary>
public static class VoyageRules
{
    private const string lostStatus = "lost";

    // The adapter (GameRules) has already turned WALL and EDGE into this one code.
    private const string illegalActionReason = "ILLEGAL_ACTION";

    /// <summary>True when the move was refused as illegal (rock or edge) and the board is not the reference board.</summary>
    public static bool IsCrash(Board board, MoveResult result)
    {
        if (result.Accepted)
        {
            return false;
        }

        if (board.Id == ReferenceBoard.Id)
        {
            return false;
        }

        return result.Reason == illegalActionReason;
    }

    /// <summary>The state after a wreck: position, score, collected and moves stay; the status becomes lost.</summary>
    public static GameState Wreck(GameState state) =>
        state with { Collected = state.Collected.ToArray(), Status = lostStatus };

    /// <summary>"EDGE" when the move would leave the board, otherwise "WALL" (only for a move the rules refused as illegal).</summary>
    public static string ReasonFor(Board board, GameState state, string direction)
    {
        var step = Academy.Rules.Rules.Directions[direction];
        var x = state.Position.X + step.Dx;
        var y = state.Position.Y + step.Dy;
        var leavesBoard = x < 0 || y < 0 || x >= board.Width || y >= board.Height;
        return leavesBoard ? "EDGE" : "WALL";
    }
}
