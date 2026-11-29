using System.Text.Json.Nodes;
using Academy.Api.Boards;
using Academy.Shared;
using Xunit;

namespace Academy.Api.Tests;

/// <summary>
/// Step 20 (mutation testing): what the first tests of the board generator and the fallback loader left open. Each part of the board
/// file is needed on its own, the start-up messages say which file and why (the owner reads them in the log), and the treasure ids
/// are t1, t2, t3 in order. Expected texts are written out by hand.
/// </summary>
public class BoardFileMessagesAndIdsTests
{
    private const string validBoardJson = """{"id":"x","name":"x","width":7,"height":7,"start":{"x":0,"y":0},"exit":{"x":6,"y":6},"initialMoves":40,"treasures":[],"walls":[]}""";
    private const int exampleSeed = 42;

    private static string NewTempPath()
    {
        return Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".json");
    }

    private static async Task<BoardFileException> LoadFailureAsync(string content)
    {
        var path = NewTempPath();
        await File.WriteAllTextAsync(path, content);
        try
        {
            var failure = await Assert.ThrowsAsync<BoardFileException>(() => FallbackBoardLoader.LoadAsync(path));
            Assert.Contains(path, failure.Message);
            return failure;
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("id")]
    [InlineData("name")]
    [InlineData("start")]
    [InlineData("exit")]
    [InlineData("treasures")]
    [InlineData("walls")]
    public async Task A_board_file_missing_just_one_part_is_INVALID_FILE_and_says_a_part_is_missing(string missing)
    {
        // Arrange: a complete board with exactly one part removed.
        var board = JsonNode.Parse(validBoardJson)!.AsObject();
        board.Remove(missing);

        // Act
        var failure = await LoadFailureAsync(board.ToJsonString());

        // Assert
        Assert.Equal("INVALID_FILE", failure.Code);
        Assert.Contains("is missing a part of the board", failure.Message);
    }

    [Fact]
    public async Task A_board_file_that_is_the_JSON_null_is_INVALID_FILE_and_says_a_part_is_missing()
    {
        var failure = await LoadFailureAsync("null");

        Assert.Equal("INVALID_FILE", failure.Code);
        Assert.Contains("is missing a part of the board", failure.Message);
    }

    [Fact]
    public async Task A_board_file_that_is_not_JSON_says_so()
    {
        var failure = await LoadFailureAsync("this is not json");

        Assert.Equal("INVALID_FILE", failure.Code);
        Assert.Contains("is not valid board JSON", failure.Message);
    }

    [Fact]
    public async Task A_board_file_that_breaks_the_rules_names_the_broken_rule()
    {
        // Arrange: the exit (6,6) is walled in, so the validator says EXIT_UNREACHABLE.
        var walledIn = """{"id":"x","name":"x","width":7,"height":7,"start":{"x":0,"y":0},"exit":{"x":6,"y":6},"initialMoves":40,"treasures":[],"walls":[{"x":5,"y":6},{"x":6,"y":5}]}""";

        // Act
        var failure = await LoadFailureAsync(walledIn);

        // Assert
        Assert.Equal("INVALID_FILE", failure.Code);
        Assert.Contains("breaks the board rules", failure.Message);
        Assert.Contains("EXIT_UNREACHABLE", failure.Message);
    }

    [Fact]
    public async Task A_board_file_with_two_broken_rules_lists_both_separated_by_a_comma()
    {
        // Arrange: the start (9,9) and the exit (8,8) are both outside the 7 by 7 grid.
        var twoProblems = """{"id":"x","name":"x","width":7,"height":7,"start":{"x":9,"y":9},"exit":{"x":8,"y":8},"initialMoves":40,"treasures":[],"walls":[]}""";

        // Act
        var failure = await LoadFailureAsync(twoProblems);

        // Assert
        Assert.Contains("START_OUTSIDE_GRID, EXIT_OUTSIDE_GRID", failure.Message);
    }

    [Fact]
    public async Task A_missing_board_file_says_it_cannot_be_read()
    {
        // Arrange
        var missing = NewTempPath();

        // Act
        var failure = await Assert.ThrowsAsync<BoardFileException>(() => FallbackBoardLoader.LoadAsync(missing));

        // Assert
        Assert.Equal("UNAVAILABLE_FILE", failure.Code);
        Assert.Contains("cannot be read", failure.Message);
        Assert.Contains(missing, failure.Message);
    }

    [Fact]
    public void Generated_treasures_are_named_t1_t2_t3_in_order()
    {
        // Arrange
        var generator = new BoardGenerator(ReferenceBoard.Value, new CapturingLogger<BoardGenerator>(), seed => new SeededRandom(seed));

        // Act
        var board = generator.Generate(exampleSeed);

        // Assert
        Assert.Equal(new[] { "t1", "t2", "t3" }, board.Treasures.Select(treasure => treasure.Id).ToArray());
    }
}
