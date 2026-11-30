using Academy.Rules;

namespace Academy.Boards;

/// <summary>The fixed numbers of the 7 by 7 random board (ADR 0008 and 0010). The same for every new or reset session.</summary>
public static class BoardConstants
{
    // The board is a square of this many cells per side; 49 cells is small enough that the BFS checks cost almost nothing.
    public const int BoardSize = 7;

    // Three treasures keep the best-route search to 3 x 2 x 1 = 6 orders, so a brute-force check is cheap (ADR 0010).
    public const int TreasureCount = 3;

    // Each treasure is worth the same, so a full run scores 3 x 10 = 30 (ADR 0008), the number the win test checks.
    public const int TreasureValue = 10;

    // About 20% of the 49 cells; a fixed count (not a percentage) so the difficulty stays the same every game.
    public const int WallCount = 10;

    // Tries before giving up on random walls: a board is unsolvable only now and then, so 100 tries almost never run out,
    // and 100 searches of a 49-cell grid still cost almost nothing (ADR 0010). After that the fallback board is used.
    public const int MaximumGenerationAttempts = 100;

    // Slack added to the shortest route, so a good player has room for a few wrong turns (budget = the larger of shortest route + this and MinimumMoveBudget).
    public const int ExtraMovesAllowed = 10;

    // The least number of moves a generated 7x7 board ever gives (owner decision 2026-11-30): a short route would otherwise leave
    // too little room to explore. The budget is the larger of this and (shortest route + ExtraMovesAllowed).
    public const int MinimumMoveBudget = 30;

    // The start and the exit are fixed in opposite corners, so the generator never has to place or avoid them.
    public static readonly Position Start = new(0, 0);

    public static readonly Position Exit = new(BoardSize - 1, BoardSize - 1);
}
