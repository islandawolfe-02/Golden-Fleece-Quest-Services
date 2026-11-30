using Academy.Api.Boards;
using Academy.Boards;
using Academy.Rules;
using Xunit;

namespace Academy.Api.Tests;

/// <summary>
/// Step 7: the fallback board file. Start-up needs it, so a missing or damaged file must stop the service with a
/// named code (UNAVAILABLE_FILE or INVALID_FILE) instead of letting a broken board reach a player.
/// </summary>
public class FallbackBoardLoaderTests
{
    private const string solutionFileName = "GoldenFleece.slnx";
    private const string fallbackFileRelativePath = "boards/fallback-7x7.json";

    // Worked out by hand in boards/README.md: a monotone route (only east and south) through the three treasures
    // exists, so the shortest route is the Manhattan distance 6 + 6 = 12, and the budget is the larger of 12 + 10 extra moves and the minimum of 30.
    private const int handCheckedBudget = 30;

    private static string RealFallbackFile()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder != null && !File.Exists(Path.Combine(folder.FullName, solutionFileName)))
        {
            folder = folder.Parent;
        }

        Assert.NotNull(folder);
        return Path.Combine(folder.FullName, fallbackFileRelativePath);
    }

    private static string NewTempPath()
    {
        return Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".json");
    }

    [Fact]
    public async Task Missing_fallback_file_stops_startup_with_UNAVAILABLE_FILE()
    {
        // Arrange
        var missingFile = NewTempPath();

        // Act
        var problem = await Assert.ThrowsAsync<BoardFileException>(() => FallbackBoardLoader.LoadAsync(missingFile));

        // Assert
        Assert.Equal("UNAVAILABLE_FILE", problem.Code);
    }

    [Theory]
    [InlineData("this is not json")]
    [InlineData("{}")]
    [InlineData("{\"id\":\"random-7x7\"}")]
    // Valid JSON and a complete board, but the exit is walled in (the validator says EXIT_UNREACHABLE).
    [InlineData("{\"id\":\"x\",\"name\":\"x\",\"width\":7,\"height\":7,\"start\":{\"x\":0,\"y\":0},\"exit\":{\"x\":6,\"y\":6},\"initialMoves\":40,\"treasures\":[],\"walls\":[{\"x\":5,\"y\":6},{\"x\":6,\"y\":5}]}")]
    public async Task Invalid_fallback_file_stops_startup_with_INVALID_FILE(string content)
    {
        // Arrange
        var badFile = NewTempPath();
        await File.WriteAllTextAsync(badFile, content);

        // Act
        BoardFileException problem;
        try
        {
            problem = await Assert.ThrowsAsync<BoardFileException>(() => FallbackBoardLoader.LoadAsync(badFile));
        }
        finally
        {
            File.Delete(badFile);
        }

        // Assert
        Assert.Equal("INVALID_FILE", problem.Code);
    }

    [Fact]
    public async Task Fallback_file_passes_the_same_validator()
    {
        // Arrange
        var path = RealFallbackFile();

        // Act
        var board = await FallbackBoardLoader.LoadAsync(path);

        // Assert
        Assert.Empty(BoardValidator.Check(board));
        Assert.Equal("random-7x7", board.Id);
        Assert.Equal(7, board.Width);
        Assert.Equal(7, board.Height);
        Assert.Equal(BoardConstants.Start, board.Start);
        Assert.Equal(BoardConstants.Exit, board.Exit);
        Assert.Equal(3, board.Treasures.Count);
        Assert.Equal(10, board.Walls.Count);
        Assert.Equal(handCheckedBudget, board.InitialMoves);
    }
}
