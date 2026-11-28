using Academy.Rules;

namespace Academy.Api.Boards;

/// <summary>
/// Checks a board against the rules of ADR 0008 and says which rules it breaks. Pure: no I/O, clock or randomness,
/// and the board is never changed. It expects a well-formed board (no missing parts), which the session-store checks
/// where the data enters.
/// Order of the checks: size, then placement and counts, then reachability, then the budget. Each check needs the
/// earlier ones to hold (a grid with no size cannot be searched), so the answer stops at the first group that
/// fails; that also keeps one mistake from being reported many times.
/// </summary>
public static class BoardValidator
{
    public const string SizeNotPositive = "SIZE_NOT_POSITIVE";
    public const string SizeTooLarge = "SIZE_TOO_LARGE";
    public const string StartIsExit = "START_IS_EXIT";
    public const string TreasureOnStart = "TREASURE_ON_START";
    public const string TreasureOnExit = "TREASURE_ON_EXIT";
    public const string DuplicateTreasure = "DUPLICATE_TREASURE";
    public const string DuplicateWall = "DUPLICATE_WALL";
    public const string TreasureValueNotPositive = "TREASURE_VALUE_NOT_POSITIVE";
    public const string InitialMovesNotPositive = "INITIAL_MOVES_NOT_POSITIVE";
    public const string StartOutsideGrid = "START_OUTSIDE_GRID";
    public const string StartOnWall = "START_ON_WALL";
    public const string ExitOutsideGrid = "EXIT_OUTSIDE_GRID";
    public const string ExitOnWall = "EXIT_ON_WALL";
    public const string TreasureOutsideGrid = "TREASURE_OUTSIDE_GRID";
    public const string TreasureOnWall = "TREASURE_ON_WALL";
    public const string TooManyWalls = "TOO_MANY_WALLS";
    public const string TooManyTreasures = "TOO_MANY_TREASURES";
    public const string TreasureUnreachable = "TREASURE_UNREACHABLE";
    public const string ExitUnreachable = "EXIT_UNREACHABLE";
    public const string BudgetBelowShortestRoute = "BUDGET_BELOW_SHORTEST_ROUTE";

    // No side may be longer than the generated board (7); a bigger size would only make the search tables huge.
    private const int maximumBoardSide = BoardConstants.BoardSize;

    /// <summary>The broken rules, in the order checked. An empty list means the board is valid.</summary>
    public static IReadOnlyList<string> Check(Board board)
    {
        var problems = new List<string>();

        if (board.Width <= 0 || board.Height <= 0)
        {
            problems.Add(SizeNotPositive);
            return problems;
        }

        if (board.Width > maximumBoardSide || board.Height > maximumBoardSide)
        {
            problems.Add(SizeTooLarge);
            return problems;
        }

        var grid = new BoardGrid(board);
        CheckPlacementAndCounts(board, grid, problems);
        if (problems.Count > 0)
        {
            return problems;
        }

        CheckReachability(board, grid, problems);
        if (problems.Count > 0)
        {
            return problems;
        }

        CheckBudget(board, problems);
        return problems;
    }

    private static void CheckPlacementAndCounts(Board board, BoardGrid grid, List<string> problems)
    {
        AddPlacementProblem(grid, board.Start, StartOutsideGrid, StartOnWall, problems);
        AddPlacementProblem(grid, board.Exit, ExitOutsideGrid, ExitOnWall, problems);

        foreach (var treasure in board.Treasures)
        {
            AddPlacementProblem(grid, new Position(treasure.X, treasure.Y), TreasureOutsideGrid, TreasureOnWall, problems);
        }

        AddOverlapProblems(board, problems);

        if (board.Walls.Count > BoardConstants.WallCount)
        {
            problems.Add(TooManyWalls);
        }

        if (board.Treasures.Count > TreasureOrders.MaxSupportedCount)
        {
            problems.Add(TooManyTreasures);
        }

        if (board.InitialMoves <= 0)
        {
            problems.Add(InitialMovesNotPositive);
        }
    }

    // ADR 0008: nothing overlaps and nothing sits on the start or the exit. Cells are compared by value (Position is a record).
    private static void AddOverlapProblems(Board board, List<string> problems)
    {
        if (board.Start == board.Exit)
        {
            problems.Add(StartIsExit);
        }

        var treasureCells = new HashSet<Position>();
        foreach (var treasure in board.Treasures)
        {
            var cell = new Position(treasure.X, treasure.Y);
            if (cell == board.Start)
            {
                problems.Add(TreasureOnStart);
            }

            if (cell == board.Exit)
            {
                problems.Add(TreasureOnExit);
            }

            if (!treasureCells.Add(cell))
            {
                problems.Add(DuplicateTreasure);
            }

            if (treasure.Value <= 0)
            {
                problems.Add(TreasureValueNotPositive);
            }
        }

        if (new HashSet<Position>(board.Walls).Count != board.Walls.Count)
        {
            problems.Add(DuplicateWall);
        }
    }

    // A cell must be on the grid first; only then can it be asked whether it is a wall.
    private static void AddPlacementProblem(BoardGrid grid, Position cell, string outsideProblem, string onWallProblem, List<string> problems)
    {
        if (!grid.IsInside(cell))
        {
            problems.Add(outsideProblem);
        }
        else if (grid.IsWall(cell))
        {
            problems.Add(onWallProblem);
        }
    }

    private static void CheckReachability(Board board, BoardGrid grid, List<string> problems)
    {
        var fromStart = grid.DistancesFrom(board.Start);

        foreach (var treasure in board.Treasures)
        {
            if (fromStart[treasure.X, treasure.Y] is null)
            {
                problems.Add(TreasureUnreachable);
            }
        }

        if (fromStart[board.Exit.X, board.Exit.Y] is null)
        {
            problems.Add(ExitUnreachable);
        }
    }

    private static void CheckBudget(Board board, List<string> problems)
    {
        var shortestRoute = RouteCalculator.ShortestRoute(board);
        if (shortestRoute is not null && board.InitialMoves < shortestRoute.Value)
        {
            problems.Add(BudgetBelowShortestRoute);
        }
    }
}
