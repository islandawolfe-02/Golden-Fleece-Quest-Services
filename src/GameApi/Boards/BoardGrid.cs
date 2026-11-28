using Academy.Rules;

namespace Academy.Api.Boards;

/// <summary>
/// The walls of a board as a grid you can ask questions of: is a cell inside, is it a wall, how far is every cell
/// from one cell. Pure: no I/O, clock or randomness, and it never changes the board it was built from.
/// </summary>
public sealed class BoardGrid
{
    // The four single steps of a move: north (y - 1), east (x + 1), south (y + 1), west (x - 1), as in the rules.
    private static readonly Position[] steps = [new(0, -1), new(1, 0), new(0, 1), new(-1, 0)];

    private readonly HashSet<Position> walls;

    public BoardGrid(Board board)
    {
        Width = board.Width;
        Height = board.Height;
        walls = new HashSet<Position>(board.Walls);
    }

    public int Width { get; }

    public int Height { get; }

    public bool IsInside(Position cell)
    {
        return cell.X >= 0 && cell.X < Width && cell.Y >= 0 && cell.Y < Height;
    }

    public bool IsWall(Position cell)
    {
        return walls.Contains(cell);
    }

    /// <summary>
    /// The fewest moves from one cell to every cell, found by breadth-first search. The answer for a cell that cannot
    /// be reached (behind walls, or itself a wall) is null, never -1, so it cannot be added up by mistake.
    /// Index it as distances[x, y]. A start that is outside the grid or on a wall reaches nothing.
    /// </summary>
    public int?[,] DistancesFrom(Position from)
    {
        var distances = new int?[Width, Height];
        if (!IsInside(from) || IsWall(from))
        {
            return distances;
        }

        var waiting = new Queue<Position>();
        distances[from.X, from.Y] = 0;
        waiting.Enqueue(from);

        while (waiting.Count > 0)
        {
            var current = waiting.Dequeue();
            var currentDistance = distances[current.X, current.Y]!.Value;

            foreach (var step in steps)
            {
                var next = new Position(current.X + step.X, current.Y + step.Y);
                if (IsInside(next) && !IsWall(next) && distances[next.X, next.Y] is null)
                {
                    distances[next.X, next.Y] = currentDistance + 1;
                    waiting.Enqueue(next);
                }
            }
        }

        return distances;
    }
}
