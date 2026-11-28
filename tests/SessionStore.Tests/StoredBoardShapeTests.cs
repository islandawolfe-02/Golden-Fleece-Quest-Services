using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Academy.SessionStore.Tests;

/// <summary>
/// Step 6 pre-fix: a stored board with missing parts (damaged data) is an error on load, never a board with null
/// members handed to the rules. The rows are written by raw SQL, the way damaged data would arrive.
/// </summary>
public class StoredBoardShapeTests
{
    private const string startStateJson = """{"position":{"x":0,"y":0},"movesRemaining":6,"score":0,"collected":[],"status":"playing"}""";

    // Each stored board lacks required parts: nothing at all, or only an id.
    public static TheoryData<string, string> DamagedBoards => new()
    {
        { "empty object", "{}" },
        { "only an id", """{"id":"x"}""" },
    };

    private static async Task InsertRowAsync(StoreHost host, string boardJson)
    {
        await using var connection = new SqliteConnection($"Data Source={host.DatabasePath}");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO Sessions (SessionId, BoardId, StateJson, BoardJson) VALUES ('s-damaged', 'x', '" + startStateJson + "', '" + boardJson + "')";
        await command.ExecuteNonQueryAsync();
    }

    [Theory]
    [MemberData(nameof(DamagedBoards))]
    public async Task Loading_a_session_whose_stored_board_is_missing_parts_is_a_500_not_a_board_with_nulls(string reason, string boardJson)
    {
        // Arrange
        await using var host = await StoreHost.StartMigratedAsync(trainingFailures: false);
        await InsertRowAsync(host, boardJson);

        // Act
        using var response = await host.Client.GetAsync("/internal/sessions/s-damaged");
        var body = await response.Content.ReadFromJsonAsync<JsonNode>();

        // Assert
        Assert.True(response.StatusCode == HttpStatusCode.InternalServerError, reason);
        Assert.Equal("INTERNAL_ERROR", (string?)body!["code"]);
    }
}
