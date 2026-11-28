namespace Academy.Api.Boards;

/// <summary>
/// Every order in which the treasures can be collected, as one table, so the route search can try them all.
/// The table has factorial(count) entries and only goes up to 3 treasures (6 orders): brute force is cheap there
/// (ADR 0010). Each order lists positions in the board's treasure list (0 is the first treasure).
/// </summary>
public static class TreasureOrders
{
    /// <summary>The most treasures the table covers. More would need a bigger table (or a smarter search) and a new ADR.</summary>
    public const int MaxSupportedCount = 3;

    private static readonly Dictionary<int, IReadOnlyList<IReadOnlyList<int>>> ordersByCount = new()
    {
        { 0, [[]] },
        { 1, [[0]] },
        { 2, [[0, 1], [1, 0]] },
        { 3, [[0, 1, 2], [0, 2, 1], [1, 0, 2], [1, 2, 0], [2, 0, 1], [2, 1, 0]] },
    };

    public static IReadOnlyList<IReadOnlyList<int>> For(int treasureCount)
    {
        if (treasureCount < 0 || treasureCount > MaxSupportedCount)
        {
            throw new ArgumentOutOfRangeException(nameof(treasureCount), treasureCount, $"The orders table covers 0 to {MaxSupportedCount} treasures.");
        }

        return ordersByCount[treasureCount];
    }
}
