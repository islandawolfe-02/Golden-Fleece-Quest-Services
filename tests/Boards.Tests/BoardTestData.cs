using Academy.Rules;

namespace Academy.Boards.Tests;

/// <summary>
/// Boards written by hand for the board tests. Every expected number in the tests is worked out on paper from these
/// pictures, never taken from the code under test. Coordinates are (x, y); y grows downwards.
/// </summary>
internal static class BoardTestData
{
    /// <summary>The shortest route on <see cref="Known"/>, worked out by hand in the picture below.</summary>
    internal const int KnownShortestRoute = 11;

    /// <summary>
    /// The known board, 4 wide and 3 high (S start, E exit, t treasure, # wall):
    /// <code>
    ///        x=0 x=1 x=2 x=3
    ///  y=0    S   .   .   t1
    ///  y=1    #   #   .   #
    ///  y=2    t2  .   .   E
    /// </code>
    /// The only way between the top row and the bottom row is the gap at (2,1).
    /// Hand-computed walking distances: start to t1 3, start to t2 6, t1 to t2 5, t1 to exit 4, t2 to exit 3.
    /// Order t1 then t2: 3 + 5 + 3 = 11. Order t2 then t1: 6 + 5 + 4 = 15. So the shortest route is 11 moves.
    /// </summary>
    internal static Board Known(int initialMoves)
    {
        return new Board(
            Id: "known-4x3",
            Name: "Known four by three",
            Width: 4,
            Height: 3,
            Start: new Position(0, 0),
            Walls: [new Position(0, 1), new Position(1, 1), new Position(3, 1)],
            Treasures: [new Treasure("t1", 3, 0, 10), new Treasure("t2", 0, 2, 10)],
            Exit: new Position(3, 2),
            InitialMoves: initialMoves);
    }

    /// <summary>A 3 by 3 board with a wall column at x=1, so the right-hand column cannot be reached from the start.</summary>
    internal static Board SealedColumn()
    {
        return new Board(
            Id: "sealed-3x3",
            Name: "Sealed column",
            Width: 3,
            Height: 3,
            Start: new Position(0, 0),
            Walls: [new Position(1, 0), new Position(1, 1), new Position(1, 2)],
            Treasures: [],
            Exit: new Position(2, 2),
            InitialMoves: 10);
    }

    /// <summary>3 by 3. Treasure t1 at (2,0) is boxed in by walls (1,0) and (2,1); the exit (2,2) is reachable through the middle.</summary>
    internal static Board TreasureBoxedIn()
    {
        return new Board(
            Id: "boxed-treasure",
            Name: "Boxed in treasure",
            Width: 3,
            Height: 3,
            Start: new Position(0, 0),
            Walls: [new Position(1, 0), new Position(2, 1)],
            Treasures: [new Treasure("t1", 2, 0, 10)],
            Exit: new Position(2, 2),
            InitialMoves: 10);
    }

    /// <summary>3 by 3. The exit (2,2) is boxed in by walls (1,2) and (2,1); the treasure at (2,0) is reachable along the top row.</summary>
    internal static Board ExitBoxedIn()
    {
        return new Board(
            Id: "boxed-exit",
            Name: "Boxed in exit",
            Width: 3,
            Height: 3,
            Start: new Position(0, 0),
            Walls: [new Position(1, 2), new Position(2, 1)],
            Treasures: [new Treasure("t1", 2, 0, 10)],
            Exit: new Position(2, 2),
            InitialMoves: 10);
    }

    /// <summary>
    /// A 7 by 7 board with eleven walls (one more than the allowed ten), none on the start or the exit, no treasures.
    /// Row y=3 is walled for x=0..5 (gap at x=6) and row y=5 for x=1..5 (gap at x=0), so the exit stays reachable
    /// (12 moves) even with the last wall removed.
    /// </summary>
    internal static Board ElevenWalls()
    {
        var walls = new List<Position>();
        for (var x = 0; x <= 5; x++)
        {
            walls.Add(new Position(x, 3));
        }

        for (var x = 1; x <= 5; x++)
        {
            walls.Add(new Position(x, 5));
        }

        return new Board("eleven-walls", "Eleven walls", 7, 7, new Position(0, 0), walls, [], new Position(6, 6), 40);
    }
}
