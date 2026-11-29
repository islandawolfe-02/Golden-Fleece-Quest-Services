using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Academy.Api;
using Academy.Rules;
using Academy.Shared;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Academy.SessionStore.Tests;

/// <summary>
/// Step 10 pre-fix: two real connections on one file database. A save that finds the database write-locked by another
/// request must end as StaleVersion (412 STALE_VERSION), not as an unhandled SqliteException (500), and write nothing.
/// </summary>
public class BusyDatabaseTests
{
    private const string startStateJson = """{"position":{"x":0,"y":0},"movesRemaining":6,"score":0,"collected":[],"status":"playing"}""";
    private const string movedStateJson = """{"position":{"x":1,"y":0},"movesRemaining":5,"score":0,"collected":[],"status":"playing"}""";

    // One second, so the test does not wait the 30 seconds of the default; the code under test does not know this value.
    private const string shortBusyWait = "Default Timeout=1";

    [Fact]
    public async Task Save_that_finds_the_database_write_locked_returns_StaleVersion_and_writes_nothing()
    {
        // Arrange: a stored session, and a second connection that holds the write lock (as a concurrent request would).
        await using var host = await StoreHost.StartMigratedAsync(trainingFailures: false);
        var createBody = "{\"sessionId\":\"s-busy\",\"boardId\":\"reference\",\"state\":" + startStateJson + ",\"board\":" + TestBoards.referenceJson + ",\"failAfterWrite\":false}";
        using var created = await host.Client.PostAsync("/internal/sessions", new StringContent(createBody, Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        await using var rival = new SqliteConnection($"Data Source={host.DatabasePath}");
        await rival.OpenAsync();
        await ExecuteAsync(rival, "BEGIN IMMEDIATE");
        var options = new DbContextOptionsBuilder<GameDb>().UseSqlite($"Data Source={host.DatabasePath};{shortBusyWait}").Options;
        await using var db = new GameDb(options);
        var store = new SqliteStore(db, TimeProvider.System);
        var moved = JsonSerializer.Deserialize<GameState>(movedStateJson, JsonOptions.Web)!;

        // Act
        var result = await store.SaveMoveAsync("s-busy", moved, expectedVersion: null, failAfterWrite: false);
        await ExecuteAsync(rival, "ROLLBACK");
        var stored = await host.Client.GetFromJsonAsync<JsonNode>("/internal/sessions/s-busy");

        // Assert: told it lost the race, and the stored session is still the start state at version 0.
        Assert.Equal(SaveMoveOutcome.StaleVersion, result.Outcome);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(startStateJson), stored!["state"]));
        Assert.Equal(0, stored["version"]!.GetValue<long>());
    }

    private static async Task ExecuteAsync(SqliteConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }
}
