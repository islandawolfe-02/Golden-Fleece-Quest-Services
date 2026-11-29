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
/// request must end as Busy (503 STORE_UNAVAILABLE, "nothing was changed"), not as a false 412 STALE_VERSION and not as an unhandled SqliteException (500), and write nothing.
/// </summary>
public class BusyDatabaseTests
{
    private const string startStateJson = """{"position":{"x":0,"y":0},"movesRemaining":6,"score":0,"collected":[],"status":"playing"}""";
    private const string movedStateJson = """{"position":{"x":1,"y":0},"movesRemaining":5,"score":0,"collected":[],"status":"playing"}""";

    // One second, so the test does not wait the 30 seconds of the default; the code under test does not know this value.
    private const string shortBusyWait = "Default Timeout=1";

    [Fact]
    public async Task Save_that_finds_the_database_write_locked_returns_Busy_and_writes_nothing()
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

        // Assert: told the lock could not be had, and the stored session is still the start state at version 0.
        Assert.Equal(SaveMoveOutcome.Busy, result.Outcome);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(startStateJson), stored!["state"]));
        Assert.Equal(0, stored["version"]!.GetValue<long>());
    }

    [Fact]
    public async Task Move_route_answers_503_STORE_UNAVAILABLE_when_the_database_stays_locked_and_a_real_stale_version_stays_412()
    {
        // Arrange: a stored session at version 0 and a rival connection that holds the write lock.
        await using var host = await StoreHost.StartMigratedAsync(trainingFailures: false);
        var createBody = "{\"sessionId\":\"s-busy2\",\"boardId\":\"reference\",\"state\":" + startStateJson + ",\"board\":" + TestBoards.referenceJson + ",\"failAfterWrite\":false}";
        using var created = await host.Client.PostAsync("/internal/sessions", new StringContent(createBody, Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var moveBody = "{\"state\":" + movedStateJson + ",\"failAfterWrite\":false,\"expectedVersion\":0}";
        var staleBody = "{\"state\":" + movedStateJson + ",\"failAfterWrite\":false,\"expectedVersion\":7}";
        await using var rival = new SqliteConnection($"Data Source={host.DatabasePath}");
        await rival.OpenAsync();
        await ExecuteAsync(rival, "BEGIN IMMEDIATE");

        // Act: the store waits its lock wait, then answers. Afterwards the lock is released and a wrong version is sent.
        using var busy = await host.Client.PostAsync("/internal/sessions/s-busy2/moves", new StringContent(moveBody, Encoding.UTF8, "application/json"));
        var busyJson = await busy.Content.ReadFromJsonAsync<JsonNode>();
        await ExecuteAsync(rival, "ROLLBACK");
        using var stale = await host.Client.PostAsync("/internal/sessions/s-busy2/moves", new StringContent(staleBody, Encoding.UTF8, "application/json"));

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, busy.StatusCode);
        Assert.Equal("STORE_UNAVAILABLE", busyJson!["code"]!.GetValue<string>());
        Assert.Contains("nothing was changed", busyJson["message"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
    }

    [Fact]
    public async Task Create_route_answers_503_STORE_UNAVAILABLE_when_the_database_stays_locked_and_stores_nothing()
    {
        // Arrange (step 14a): a rival connection holds the write lock, and a new session is posted.
        await using var host = await StoreHost.StartMigratedAsync(trainingFailures: false);
        var createBody = "{\"sessionId\":\"s-busy-create\",\"boardId\":\"reference\",\"state\":" + startStateJson + ",\"board\":" + TestBoards.referenceJson + ",\"failAfterWrite\":false}";
        await using var rival = new SqliteConnection($"Data Source={host.DatabasePath}");
        await rival.OpenAsync();
        await ExecuteAsync(rival, "BEGIN IMMEDIATE");

        // Act: the store waits its lock wait, then answers. Afterwards the lock is released and the session is looked up.
        using var busy = await host.Client.PostAsync("/internal/sessions", new StringContent(createBody, Encoding.UTF8, "application/json"));
        var busyJson = await busy.Content.ReadFromJsonAsync<JsonNode>();
        await ExecuteAsync(rival, "ROLLBACK");
        using var lookup = await host.Client.GetAsync("/internal/sessions/s-busy-create");

        // Assert: a busy answer that says nothing was changed (not a 500), and the session was not stored.
        Assert.Equal(HttpStatusCode.ServiceUnavailable, busy.StatusCode);
        Assert.Equal("STORE_UNAVAILABLE", busyJson!["code"]!.GetValue<string>());
        Assert.Contains("nothing was changed", busyJson["message"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.NotFound, lookup.StatusCode);
    }

    private static async Task ExecuteAsync(SqliteConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }
}
