using Academy.Boards;
using Academy.Rules;

namespace Academy.Api.Boards;

/// <summary>
/// Makes the random 7 by 7 board (ADR 0008 and 0010): start and exit fixed in the corners, three treasures and ten
/// walls on different free cells. A try is kept only when every treasure and the exit can be reached; the move budget
/// is the shortest route plus the extra moves. After MaximumGenerationAttempts failed tries the fallback board is used.
/// The same seed always gives the same board.
/// </summary>
public sealed class BoardGenerator
{
    public const string BoardId = "random-7x7";
    public const string BoardName = "Random 7x7";

    private readonly Board fallback;
    private readonly ILogger<BoardGenerator> logger;
    private readonly Func<int, IRandomSource> randomFor;

    /// <param name="fallback">The known-good board used when no try works (see FallbackBoardLoader).</param>
    /// <param name="logger">Receives the warning when the fallback is used.</param>
    /// <param name="randomFor">Makes the random source for one seed (the real one is <c>seed => new SeededRandom(seed)</c>).</param>
    public BoardGenerator(Board fallback, ILogger<BoardGenerator> logger, Func<int, IRandomSource> randomFor)
    {
        this.fallback = fallback;
        this.logger = logger;
        this.randomFor = randomFor;
    }

    public Board Generate(int seed)
    {
        var random = randomFor(seed);

        for (var attempt = 1; attempt <= BoardConstants.MaximumGenerationAttempts; attempt++)
        {
            var board = TryOnce(random);
            if (board is not null)
            {
                return board;
            }
        }

        // Rare, so it is a warning with the seed: the same seed reproduces the failed tries.
        logger.LogWarning("Board generation used the fallback board after {Attempts} tries; seed {Seed}",
            BoardConstants.MaximumGenerationAttempts, seed);
        return fallback;
    }

    // One try: pick the cells, then keep the board only when it can be won (null means "try again").
    private static Board? TryOnce(IRandomSource random)
    {
        var cells = PickCells(random, BoardConstants.TreasureCount + BoardConstants.WallCount);

        var treasures = new List<Treasure>();
        for (var i = 0; i < BoardConstants.TreasureCount; i++)
        {
            treasures.Add(new Treasure($"t{i + 1}", cells[i].X, cells[i].Y, BoardConstants.TreasureValue));
        }

        var walls = cells.GetRange(BoardConstants.TreasureCount, BoardConstants.WallCount);

        // The budget is not known yet; a placeholder lets the route calculator measure the board.
        var board = new Board(BoardId, BoardName, BoardConstants.BoardSize, BoardConstants.BoardSize,
            BoardConstants.Start, walls, treasures, BoardConstants.Exit, InitialMoves: 1);

        var budget = RouteCalculator.MoveBudget(board);
        if (budget is null)
        {
            return null;
        }

        return board with { InitialMoves = budget.Value };
    }

    // Picks `count` different cells from the free cells (not the start, not the exit), listed row by row first.
    // Partial shuffle: swap a random later cell into each place in turn, so no cell is picked twice.
    private static List<Position> PickCells(IRandomSource random, int count)
    {
        var free = new List<Position>();
        for (var y = 0; y < BoardConstants.BoardSize; y++)
        {
            for (var x = 0; x < BoardConstants.BoardSize; x++)
            {
                var cell = new Position(x, y);
                if (cell != BoardConstants.Start && cell != BoardConstants.Exit)
                {
                    free.Add(cell);
                }
            }
        }

        for (var i = 0; i < count; i++)
        {
            var j = i + random.Next(free.Count - i);
            (free[i], free[j]) = (free[j], free[i]);
        }

        return free.GetRange(0, count);
    }
}
