using Academy.Rules;

namespace Academy.Shared;

// >>> P5 owned: O6, the supplied ReferenceBoard (src/GameApi/Contracts.cs) moved here, values unchanged, because
// both services need it: game-api starts reference sessions with it, and the session-store reads old rows as it.
/// <summary>The supplied 3 by 3 board (same values as fixtures/board-reference.json).</summary>
public static class ReferenceBoard
{
    public const string Id = "reference";

    public static readonly Board Value = new(
        Id: Id,
        Name: "Reference treasure hunt",
        Width: 3,
        Height: 3,
        Start: new Position(0, 0),
        Walls: [new Position(1, 1)],
        Treasures: [new Treasure("t1", 2, 0, 10)],
        Exit: new Position(2, 2),
        InitialMoves: 6);
}
// <<< P5 owned
