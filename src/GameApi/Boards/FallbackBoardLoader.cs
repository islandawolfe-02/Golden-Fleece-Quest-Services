using System.Text.Json;
using Academy.Boards;
using Academy.Rules;
using Academy.Shared;

namespace Academy.Api.Boards;

/// <summary>
/// Reads the one known-good fallback board from its JSON file and checks it with the same validator as every other
/// board. Asynchronous because it reads a file (C13). Any problem becomes a <see cref="BoardFileException"/>.
/// </summary>
public static class FallbackBoardLoader
{
    public static async Task<Board> LoadAsync(string path, CancellationToken cancellationToken = default)
    {
        var text = await ReadTextAsync(path, cancellationToken);
        var board = Parse(path, text);

        var problems = BoardValidator.Check(board);
        if (problems.Count > 0)
        {
            throw new BoardFileException(BoardFileException.InvalidFile,
                $"The fallback board file {path} breaks the board rules: {string.Join(", ", problems)}.");
        }

        return board;
    }

    private static async Task<string> ReadTextAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            return await File.ReadAllTextAsync(path, cancellationToken);
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            throw new BoardFileException(BoardFileException.UnavailableFile,
                $"The fallback board file {path} cannot be read.", problem);
        }
    }

    // JSON that is malformed, or that leaves out a part of the board, is INVALID_FILE (the validator needs every part).
    private static Board Parse(string path, string text)
    {
        Board? board;
        try
        {
            board = JsonSerializer.Deserialize<Board>(text, JsonOptions.Web);
        }
        catch (JsonException problem)
        {
            throw new BoardFileException(BoardFileException.InvalidFile,
                $"The fallback board file {path} is not valid board JSON.", problem);
        }

        if (board is null || board.Id is null || board.Name is null || board.Start is null || board.Exit is null
            || board.Walls is null || board.Treasures is null)
        {
            throw new BoardFileException(BoardFileException.InvalidFile,
                $"The fallback board file {path} is missing a part of the board.");
        }

        return board;
    }
}
