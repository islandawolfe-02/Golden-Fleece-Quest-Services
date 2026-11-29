using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Academy.Hint.Tests;

/// <summary>
/// Step 14a (the parent's review of step 11): the hint service does not trust its caller, so a request that breaks the board
/// rules (a start, exit, wall or position off the grid, a position on a wall, a board bigger than 7 by 7, too many walls,
/// treasures or collected ids, a negative version) is 400 INVALID_REQUEST and the model is never asked. The cell lists are
/// written out by hand (a 7 by 7 board has room for them all).
/// </summary>
public class HintRequestRuleTests
{
    private const string hintUrl = "/internal/hint";
    private const string cornerStart = """{"x":0,"y":0}""";
    private const string cornerExit = """{"x":2,"y":2}""";
    private const string centreWall = """[{"x":1,"y":1}]""";
    private const string oneTreasure = """[{"id":"t1","x":2,"y":0,"value":10}]""";

    // Eleven distinct cells on a 7 by 7 board: one more than the ten walls of a generated board.
    private const string elevenWalls = """[{"x":0,"y":3},{"x":1,"y":3},{"x":2,"y":3},{"x":3,"y":3},{"x":4,"y":3},{"x":5,"y":3},{"x":6,"y":3},{"x":0,"y":5},{"x":1,"y":5},{"x":2,"y":5},{"x":3,"y":5}]""";
    // Ten walls with a gap at (6,3), so the board is winnable (the hint service now runs the shared board validator).
    private const string tenWalls = """[{"x":0,"y":3},{"x":1,"y":3},{"x":2,"y":3},{"x":3,"y":3},{"x":4,"y":3},{"x":5,"y":3},{"x":0,"y":5},{"x":1,"y":5},{"x":2,"y":5},{"x":3,"y":5}]""";
    private const string fourTreasures = """[{"id":"t1","x":2,"y":0,"value":10},{"id":"t2","x":3,"y":0,"value":10},{"id":"t3","x":4,"y":0,"value":10},{"id":"t4","x":5,"y":0,"value":10}]""";
    private const string threeTreasures = """[{"id":"t1","x":2,"y":0,"value":10},{"id":"t2","x":3,"y":0,"value":10},{"id":"t3","x":4,"y":0,"value":10}]""";

    private static string Board(int width = 3, int height = 3, string start = cornerStart, string walls = centreWall, string treasures = oneTreasure, string exit = cornerExit)
    {
        return "{\"id\":\"b\",\"name\":\"n\",\"width\":" + width + ",\"height\":" + height + ",\"start\":" + start + ",\"walls\":" + walls
            + ",\"treasures\":" + treasures + ",\"exit\":" + exit + ",\"initialMoves\":40}";
    }

    private static string State(string position = cornerStart, string collected = "[]", int movesRemaining = 5)
    {
        return "{\"position\":" + position + ",\"movesRemaining\":" + movesRemaining + ",\"score\":0,\"collected\":" + collected + ",\"status\":\"playing\"}";
    }

    private static string Request(string board, string state, int version = 0)
    {
        return "{\"board\":" + board + ",\"state\":" + state + ",\"stateVersion\":" + version + "}";
    }

    public static TheoryData<string, string> BreakingRequests() => new()
    {
        { "start off the grid", Request(Board(start: """{"x":3,"y":0}"""), State()) },
        { "start on a wall", Request(Board(start: """{"x":1,"y":1}"""), State()) },
        { "exit off the grid", Request(Board(exit: """{"x":2,"y":3}"""), State()) },
        { "exit on a wall", Request(Board(exit: """{"x":1,"y":1}"""), State()) },
        { "position off the grid", Request(Board(), State(position: """{"x":5,"y":5}""")) },
        { "position with a negative coordinate", Request(Board(), State(position: """{"x":-1,"y":0}""")) },
        { "position on a wall", Request(Board(), State(position: """{"x":1,"y":1}""")) },
        { "board wider than 7", Request(Board(width: 8), State()) },
        { "board taller than 7", Request(Board(height: 1000), State()) },
        { "negative state version", Request(Board(), State(), version: -1) },
        { "11 walls", Request(Board(width: 7, height: 7, walls: elevenWalls, exit: """{"x":6,"y":6}"""), State()) },
        { "a wall off the grid", Request(Board(walls: """[{"x":9,"y":9}]"""), State()) },
        { "4 treasures", Request(Board(width: 7, height: 7, walls: tenWalls, treasures: fourTreasures, exit: """{"x":6,"y":6}"""), State()) },
        { "a treasure off the grid", Request(Board(treasures: """[{"id":"t1","x":9,"y":0,"value":10}]"""), State()) },
        { "more collected ids than treasures", Request(Board(), State(collected: """["t1","t1"]""")) },
        { "a collected id that is not a treasure", Request(Board(), State(collected: """["t9"]""")) },
        { "more moves left than the board allows", Request(Board(), State(movesRemaining: 99)) },
        { "a treasure on a wall", Request(Board(treasures: """[{"id":"t1","x":1,"y":1,"value":10}]"""), State()) },
        { "a treasure on the start", Request(Board(treasures: """[{"id":"t1","x":0,"y":0,"value":10}]"""), State()) },
        { "two walls on the same cell", Request(Board(walls: """[{"x":1,"y":1},{"x":1,"y":1}]"""), State()) },
        { "two treasures with the same id", Request(Board(treasures: """[{"id":"t1","x":2,"y":0,"value":10},{"id":"t1","x":0,"y":2,"value":10}]"""), State()) },
        { "an unreachable treasure", Request(Board(walls: """[{"x":1,"y":0},{"x":1,"y":1},{"x":0,"y":1}]"""), State()) },
        { "a collected id repeated", Request(Board(treasures: """[{"id":"t1","x":2,"y":0,"value":10},{"id":"t2","x":0,"y":2,"value":10}]"""), State(collected: """["t1","t1"]""")) },
        { "a very long wall list", Request(Board(walls: "[" + string.Join(",", Enumerable.Repeat("""{"x":1,"y":1}""", 600)) + "]"), State()) },
    };

    private static async Task<(HttpResponseMessage Response, FixedHintModel Model)> PostAsync(string body)
    {
        var model = new FixedHintModel(new ModelReply(ModelOutcome.Answered, "east", "Never used."));
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("MODEL_URL", "http://model.test");
            builder.ConfigureTestServices(services => services.AddSingleton<IHintModelClient>(model));
        });
        using var client = factory.CreateClient();
        var response = await client.PostAsync(hintUrl, new StringContent(body, Encoding.UTF8, "application/json"));
        return (response, model);
    }

    [Theory]
    [MemberData(nameof(BreakingRequests))]
    public async Task Request_that_breaks_a_board_rule_is_400_INVALID_REQUEST_and_the_model_is_not_asked(string whatIsWrong, string body)
    {
        // Arrange: the body in the theory data; whatIsWrong only names the case in the test report.
        Assert.NotEmpty(whatIsWrong);

        // Act
        var (response, model) = await PostAsync(body);
        using var disposable = response;
        var json = await response.Content.ReadFromJsonAsync<JsonNode>();

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("INVALID_REQUEST", json!["code"]!.GetValue<string>());
        Assert.Equal(0, model.Calls);
    }

    [Fact]
    public async Task Full_size_board_with_ten_walls_and_three_treasures_is_accepted()
    {
        // Arrange: the largest board the generator makes (7 by 7, 10 walls, 3 treasures), one treasure already collected.
        var body = Request(Board(width: 7, height: 7, walls: tenWalls, treasures: threeTreasures, exit: """{"x":6,"y":6}"""), State(collected: """["t1"]"""));

        // Act
        var (response, model) = await PostAsync(body);
        using var disposable = response;

        // Assert: not refused by the new rules (a guard: it passes before and after the change).
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, model.Calls);
    }
}
