using Academy.Api.Boards;
using Academy.Boards;
using Academy.Rules;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Academy.Api.Tests;

/// <summary>
/// Step 7: the board generator. Every number in an expectation comes from ADR 0008 and 0010 or from a hand-checked
/// board, never from the generator's own output. Seeds are fixed, so nothing here depends on a clock or on luck.
/// </summary>
public class BoardGeneratorTests
{
    // ADR 0010: every one of this many seeds must give a winnable board (property test).
    private const int solvabilitySeedCount = 1000;
    private const int differentSeedCount = 20;
    private const int exampleSeed = 42;
    private const int winningScore = 30; // three treasures worth 10 each (ADR 0008)
    private const string wonStatus = "won";

    private static BoardGenerator NewGenerator(Func<int, IRandomSource> randomFor, ILogger<BoardGenerator>? logger = null)
    {
        return new BoardGenerator(FallbackBoardForTests(), logger ?? new CapturingLogger<BoardGenerator>(), randomFor);
    }

    // A tiny valid board, only used to tell "the fallback was returned" apart from "a generated board".
    private static Board FallbackBoardForTests()
    {
        return new Board("random-7x7", "Fallback marker", 7, 7, BoardConstants.Start, [],
            [new Treasure("t1", 1, 0, 10), new Treasure("t2", 2, 0, 10), new Treasure("t3", 3, 0, 10)],
            BoardConstants.Exit, 40);
    }

    private static string Layout(Board board)
    {
        var walls = string.Join(";", board.Walls.Select(w => $"{w.X},{w.Y}"));
        var treasures = string.Join(";", board.Treasures.Select(t => $"{t.X},{t.Y}"));
        return walls + "|" + treasures;
    }

    [Fact]
    public void Same_seed_gives_the_same_board()
    {
        // Arrange
        var generator = NewGenerator(seed => new SeededRandom(seed));

        // Act
        var first = generator.Generate(exampleSeed);
        var second = generator.Generate(exampleSeed);

        // Assert
        Assert.Equal(Layout(first), Layout(second));
        Assert.Equal(first.InitialMoves, second.InitialMoves);
    }

    [Fact]
    public void Twenty_different_seeds_give_more_than_one_layout()
    {
        // Arrange
        var generator = NewGenerator(seed => new SeededRandom(seed));
        var layouts = new HashSet<string>();

        // Act
        for (var seed = 1; seed <= differentSeedCount; seed++)
        {
            layouts.Add(Layout(generator.Generate(seed)));
        }

        // Assert (a generator that ignored the seed would give exactly one)
        Assert.True(layouts.Count > 1);
    }

    [Fact]
    public void Generated_board_has_three_treasures_ten_walls_no_overlap_and_nothing_on_start_or_exit()
    {
        // Arrange
        var generator = NewGenerator(seed => new SeededRandom(seed));

        // Act
        var board = generator.Generate(exampleSeed);

        // Assert
        Assert.Equal("random-7x7", board.Id);
        Assert.Equal(7, board.Width);
        Assert.Equal(7, board.Height);
        Assert.Equal(new Position(0, 0), board.Start);
        Assert.Equal(new Position(6, 6), board.Exit);
        Assert.Equal(3, board.Treasures.Count);
        Assert.Equal(10, board.Walls.Count);

        var cells = new HashSet<Position>(board.Walls);
        foreach (var treasure in board.Treasures)
        {
            Assert.Equal(BoardConstants.TreasureValue, treasure.Value);
            cells.Add(new Position(treasure.X, treasure.Y));
        }

        Assert.Equal(13, cells.Count); // 10 walls and 3 treasures, all on different cells
        Assert.DoesNotContain(board.Start, cells);
        Assert.DoesNotContain(board.Exit, cells);
    }

    [Fact]
    public void Property_every_board_for_1000_seeds_is_winnable_inside_the_budget()
    {
        // Arrange
        var generator = NewGenerator(seed => new SeededRandom(seed));

        for (var seed = 1; seed <= solvabilitySeedCount; seed++)
        {
            // Act
            var board = generator.Generate(seed);
            var shortest = RouteCalculator.ShortestRoute(board);
            var finalState = ReplayBestRoute(board);

            // Assert
            Assert.Empty(BoardValidator.Check(board));
            Assert.NotNull(shortest);
            Assert.True(board.InitialMoves >= 30); // MinimumMoveBudget
            Assert.True(board.InitialMoves >= shortest.Value + 10); // ExtraMovesAllowed = 10 (ADR 0010)
            Assert.Equal(wonStatus, finalState.Status);
            Assert.Equal(winningScore, finalState.Score);
            Assert.Equal(board.InitialMoves - shortest.Value, finalState.MovesRemaining); // the best route spent exactly the shortest route
        }
    }

    [Fact]
    public void Sealed_random_source_uses_the_fallback_and_logs_a_warning_with_the_seed()
    {
        // Arrange (a source that always picks the first free cell walls off the exit on every try)
        var random = new FixedRandom();
        var logger = new CapturingLogger<BoardGenerator>();
        var generator = NewGenerator(seed => random, logger);

        // Act
        var board = generator.Generate(exampleSeed);

        // Assert
        Assert.Equal("Fallback marker", board.Name);
        Assert.Equal(BoardConstants.MaximumGenerationAttempts * (BoardConstants.TreasureCount + BoardConstants.WallCount), random.Calls);
        var warning = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, warning.Level);
        Assert.Contains("seed", warning.Message);
        Assert.Contains(exampleSeed.ToString(), warning.Message);
        Assert.Equal(exampleSeed, warning.Values["Seed"]);
    }

    // Walks the shortest route move by move through the supplied rules, written here on purpose (a small BFS of its own),
    // so it does not trust the code under test: the best of the six treasure orders, then the exit.
    private static GameState ReplayBestRoute(Board board)
    {
        var bestMoves = new List<string>();
        var bestFound = false;
        foreach (var order in new[] { new[] { 0, 1, 2 }, new[] { 0, 2, 1 }, new[] { 1, 0, 2 }, new[] { 1, 2, 0 }, new[] { 2, 0, 1 }, new[] { 2, 1, 0 } })
        {
            var moves = new List<string>();
            var here = board.Start;
            foreach (var index in order)
            {
                var target = new Position(board.Treasures[index].X, board.Treasures[index].Y);
                moves.AddRange(MovesBetween(board, here, target));
                here = target;
            }

            moves.AddRange(MovesBetween(board, here, board.Exit));
            if (!bestFound || moves.Count < bestMoves.Count)
            {
                bestMoves = moves;
                bestFound = true;
            }
        }

        var state = Rules.Rules.InitialState(board);
        foreach (var direction in bestMoves)
        {
            var result = Rules.Rules.EvaluateMove(board, state, new MoveAction("move", direction));
            Assert.True(result.Accepted);
            state = result.State;
        }

        return state;
    }

    // The directions of a shortest walk from one cell to another (breadth-first search remembering where each cell was reached from).
    private static List<string> MovesBetween(Board board, Position from, Position to)
    {
        var cameFrom = new Dictionary<Position, (Position Previous, string Direction)>();
        var seen = new HashSet<Position> { from };
        var waiting = new Queue<Position>();
        waiting.Enqueue(from);
        var walls = new HashSet<Position>(board.Walls);

        while (waiting.Count > 0)
        {
            var current = waiting.Dequeue();
            foreach (var entry in Rules.Rules.Directions)
            {
                var next = new Position(current.X + entry.Value.Dx, current.Y + entry.Value.Dy);
                var inside = next.X >= 0 && next.X < board.Width && next.Y >= 0 && next.Y < board.Height;
                if (inside && !walls.Contains(next) && seen.Add(next))
                {
                    cameFrom[next] = (current, entry.Key);
                    waiting.Enqueue(next);
                }
            }
        }

        var path = new List<string>();
        var cell = to;
        while (cell != from)
        {
            path.Add(cameFrom[cell].Direction);
            cell = cameFrom[cell].Previous;
        }

        path.Reverse();
        return path;
    }

    /// <summary>A random source that always answers 0, so the generator takes the first free cell every time.</summary>
    private sealed class FixedRandom : IRandomSource
    {
        internal int Calls { get; private set; }

        public int Next(int upperBoundExclusive)
        {
            Calls++;
            return 0;
        }
    }
}
