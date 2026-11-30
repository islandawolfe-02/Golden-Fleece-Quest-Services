using Academy.Api.Boards;
using Academy.Boards;
using Academy.Rules;

namespace Academy.Api.Tests;

/// <summary>
/// The one board every New-game test can rely on: the board the generator makes for seed 42. It was written out by
/// hand from the generator's output once (see KnownBoardTests, which re-checks every fact here), so a test that needs
/// "a wall at a known cell" does not have to guess. Layout (S start, E exit, T treasure, # wall, . free):
///
///     x=0 1 2 3 4 5 6
///  y=0    S . T . . . .
///  y=1    . T . . . # .
///  y=2    . # . # . # .
///  y=3    # . . . . . #
///  y=4    # . # . T . .      (walls (0,4) and (2,4))
///  y=5    . # . # . . .      (walls (1,5) and (3,5))
///  y=6    . . . . . . E
/// </summary>
internal static class KnownBoard
{
    /// <summary>Give this to a <see cref="FixedSeedSource"/> to get the board above.</summary>
    internal const int Seed = 42;

    /// <summary>Shortest route 14 plus the 10 extra moves.</summary>
    internal const int InitialMoves = 30;

    /// <summary>A wall with two free cells above it, so it is easy to walk up to.</summary>
    internal static readonly Position WallCell = new(0, 3);

    /// <summary>From the start these two moves reach (0,2), the free cell directly above <see cref="WallCell"/>.</summary>
    internal static readonly string[] MovesNextToWall = ["south", "south"];

    /// <summary>From (0,2), this move goes into <see cref="WallCell"/> and must be rejected.</summary>
    internal const string DirectionIntoWall = "south";

    /// <summary>A shortest winning route (14 moves): all three treasures, then the exit. Ends with score 30 and 16 moves left.</summary>
    internal static readonly string[] WinningMoves =
    [
        "east", "east", "south", "west", "east", "south", "south",
        "east", "east", "south", "south", "south", "east", "east",
    ];

    /// <summary>Makes the board with the real generator (the fallback board is a marker that must never be used for this seed).</summary>
    internal static Board Generate()
    {
        var marker = new Board("random-7x7", "Fallback marker", 7, 7, BoardConstants.Start, [],
            [new Treasure("t1", 1, 0, 10), new Treasure("t2", 2, 0, 10), new Treasure("t3", 3, 0, 10)],
            BoardConstants.Exit, 40);
        var generator = new BoardGenerator(marker, new CapturingLogger<BoardGenerator>(), seed => new SeededRandom(seed));
        return generator.Generate(Seed);
    }
}
