using Academy.Rules;

namespace Academy.Hint.Tests;

/// <summary>
/// The supplied reference board written out by hand (not read from the code under test), and states on it.
/// Cells (x across, y down): start (0,0), wall (1,1), treasure t1 (2,0), exit (2,2), 6 moves.
/// </summary>
internal static class ReferenceCase
{
    internal const string RequestId = "req-hint-1";

    internal static readonly Board Reference = new(
        "reference",
        "Reference treasure hunt",
        3,
        3,
        new Position(0, 0),
        [new Position(1, 1)],
        [new Treasure("t1", 2, 0, 10)],
        new Position(2, 2),
        6);

    /// <summary>A playing state standing on (x, y) with 5 moves left and nothing collected.</summary>
    internal static GameState PlayingAt(int x, int y)
    {
        return new GameState(new Position(x, y), 5, 0, [], "playing");
    }

    /// <summary>A finished game: the rules accept no move.</summary>
    internal static GameState Won()
    {
        return new GameState(new Position(2, 2), 2, 10, ["t1"], "won");
    }
}
