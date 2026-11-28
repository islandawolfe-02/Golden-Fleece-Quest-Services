using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Xunit;

namespace Academy.SessionStore.Tests;

/// <summary>
/// Step 6b (defence in depth): the store runs the board validator on create, so it refuses an unwinnable or
/// overlapping board even when the caller is not game-api. Boards and expected codes are written by hand.
/// </summary>
public class StoreBoardRuleTests
{
    private const string sessionsUrl = "/internal/sessions";
    private const string sessionId = "board-rule-session";

    // 3 by 3, start (0,0), exit (2,2), walls (1,0) and (0,1) shut the start in, so the exit cannot be reached.
    private const string unreachableExitBoard = """{"id":"b6","name":"Shut in","width":3,"height":3,"start":{"x":0,"y":0},"walls":[{"x":1,"y":0},{"x":0,"y":1}],"treasures":[],"exit":{"x":2,"y":2},"initialMoves":6}""";

    // The reference board, but treasure t1 sits on the exit (2,2).
    private const string treasureOnExitBoard = """{"id":"b6","name":"On exit","width":3,"height":3,"start":{"x":0,"y":0},"walls":[{"x":1,"y":1}],"treasures":[{"id":"t1","x":2,"y":2,"value":10}],"exit":{"x":2,"y":2},"initialMoves":6}""";

    // The reference board, but t1 and t2 both sit on (2,0).
    private const string twoTreasuresOneCellBoard = """{"id":"b6","name":"Doubled","width":3,"height":3,"start":{"x":0,"y":0},"walls":[{"x":1,"y":1}],"treasures":[{"id":"t1","x":2,"y":0,"value":10},{"id":"t2","x":2,"y":0,"value":10}],"exit":{"x":2,"y":2},"initialMoves":6}""";

    // A valid 7 by 7 board: start (0,0), exit (6,6), three treasures, three walls, plenty of moves (60).
    private const string valid7x7Board = """{"id":"b6","name":"Seven","width":7,"height":7,"start":{"x":0,"y":0},"walls":[{"x":1,"y":1},{"x":2,"y":2},{"x":4,"y":4}],"treasures":[{"id":"t1","x":3,"y":0,"value":10},{"id":"t2","x":0,"y":3,"value":10},{"id":"t3","x":5,"y":2,"value":10}],"exit":{"x":6,"y":6},"initialMoves":60}""";

    private static string StartState(int moves)
    {
        return "{\"position\":{\"x\":0,\"y\":0},\"movesRemaining\":" + moves + ",\"score\":0,\"collected\":[],\"status\":\"playing\"}";
    }

    private static async Task<HttpResponseMessage> CreateAsync(HttpClient client, string boardJson, int moves)
    {
        var body = "{\"sessionId\":\"" + sessionId + "\",\"boardId\":\"b6\",\"state\":" + StartState(moves) + ",\"board\":" + boardJson + ",\"failAfterWrite\":false}";
        return await client.PostAsync(sessionsUrl, new StringContent(body, Encoding.UTF8, "application/json"));
    }

    [Theory]
    [InlineData(unreachableExitBoard, "EXIT_UNREACHABLE")]
    [InlineData(treasureOnExitBoard, "TREASURE_ON_EXIT")]
    [InlineData(twoTreasuresOneCellBoard, "DUPLICATE_TREASURE")]
    public async Task Store_create_rejects_an_unwinnable_or_overlapping_board_with_400_INVALID_REQUEST_and_stores_nothing(string boardJson, string problemCode)
    {
        // Arrange
        await using var host = await StoreHost.StartMigratedAsync(trainingFailures: false);

        // Act
        using var response = await CreateAsync(host.Client, boardJson, 6);
        var error = (await response.Content.ReadFromJsonAsync<JsonNode>())!;
        using var independentGet = await host.Client.GetAsync($"{sessionsUrl}/{sessionId}");

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("INVALID_REQUEST", (string?)error["code"]);
        Assert.Contains(problemCode, (string?)error["message"]);
        Assert.Equal(HttpStatusCode.NotFound, independentGet.StatusCode);
    }

    [Theory]
    [InlineData(TestBoards.referenceJson, 6)]
    [InlineData(valid7x7Board, 60)]
    public async Task Store_create_accepts_the_reference_board_and_a_valid_7x7_board(string boardJson, int moves)
    {
        // Arrange
        await using var host = await StoreHost.StartMigratedAsync(trainingFailures: false);
        // The create body names the board "b6", so the reference board takes that id for this test.
        var board = boardJson.Replace("\"id\":\"reference\"", "\"id\":\"b6\"");

        // Act
        using var response = await CreateAsync(host.Client, board, moves);

        // Assert
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }
}
