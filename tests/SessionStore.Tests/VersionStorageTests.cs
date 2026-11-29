using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Academy.Api;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Academy.SessionStore.Tests;

/// <summary>
/// Step 9 (M3): the stored version. A row from before M3 reads as version 0, a save with the wrong expected version is
/// refused with 412 and writes nothing, the version check is a database concurrency token, and the previous image's
/// model can still use the new database without touching the version. Expected values are written by hand.
/// </summary>
public class VersionStorageTests
{
    private const string sessionsUrl = "/internal/sessions";
    private const string previousMigration = "20261128181449_AddBoardJsonAndSeed";
    private const string startStateJson = """{"position":{"x":0,"y":0},"movesRemaining":6,"score":0,"collected":[],"status":"playing"}""";
    private const string movedStateJson = """{"position":{"x":1,"y":0},"movesRemaining":5,"score":0,"collected":[],"status":"playing"}""";
    private const string movedTwiceStateJson = """{"position":{"x":2,"y":0},"movesRemaining":4,"score":10,"collected":["t1"],"status":"playing"}""";

    private static StringContent Json(string json)
    {
        return new StringContent(json, Encoding.UTF8, "application/json");
    }

    private static string CreateBody(string id)
    {
        return "{\"sessionId\":\"" + id + "\",\"boardId\":\"reference\",\"state\":" + startStateJson + ",\"board\":" + TestBoards.referenceJson + ",\"failAfterWrite\":false}";
    }

    private static string MoveBody(string stateJson, string expectedVersionJson)
    {
        return "{\"state\":" + stateJson + ",\"failAfterWrite\":false,\"expectedVersion\":" + expectedVersionJson + "}";
    }

    private static async Task<JsonNode> GetStoredAsync(HttpClient client, string id)
    {
        using var response = await client.GetAsync($"{sessionsUrl}/{id}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonNode>())!;
    }

    private static async Task RunSqlAsync(StoreHost host, string sql)
    {
        await using var connection = new SqliteConnection($"Data Source={host.DatabasePath}");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task Legacy_row_has_version_zero()
    {
        // Arrange: a database as the previous image left it (before M3) with one row, then the new migration.
        await using var host = StoreHost.Start(trainingFailures: false);
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GameDb>();
            await db.GetService<IMigrator>().MigrateAsync(previousMigration);
        }

        await RunSqlAsync(host, "INSERT INTO Sessions (SessionId, BoardId, StateJson) VALUES ('legacy-3', 'reference', '" + startStateJson + "')");
        var exitCode = await MigrateCommand.RunAsync(host.Services, TextWriter.Null, TextWriter.Null);
        Assert.Equal(0, exitCode);

        // Act
        var stored = await GetStoredAsync(host.Client, "legacy-3");

        // Assert
        Assert.Equal(0, stored["version"]!.GetValue<long>());
    }

    [Fact]
    public async Task Lost_race_between_load_and_save_returns_412_and_writes_nothing()
    {
        // Arrange: two writers both loaded version 0. The first one saves.
        await using var host = await StoreHost.StartMigratedAsync(trainingFailures: false);
        using var created = await host.Client.PostAsync(sessionsUrl, Json(CreateBody("s-race")));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var first = await host.Client.PostAsync($"{sessionsUrl}/s-race/moves", Json(MoveBody(movedStateJson, "0")));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        // Act: the second writer saves with the same expected version 0.
        using var second = await host.Client.PostAsync($"{sessionsUrl}/s-race/moves", Json(MoveBody(movedTwiceStateJson, "0")));
        var secondBody = await second.Content.ReadFromJsonAsync<JsonNode>();
        var stored = await GetStoredAsync(host.Client, "s-race");

        // Assert: refused with 412 STALE_VERSION; the stored session is the first writer's, at version 1.
        Assert.Equal(HttpStatusCode.PreconditionFailed, second.StatusCode);
        Assert.Equal("STALE_VERSION", secondBody!["code"]!.GetValue<string>());
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(movedStateJson), stored["state"]));
        Assert.Equal(1, stored["version"]!.GetValue<long>());
    }

    [Fact]
    public async Task Save_without_an_expected_version_still_adds_one()
    {
        // Arrange
        await using var host = await StoreHost.StartMigratedAsync(trainingFailures: false);
        using var created = await host.Client.PostAsync(sessionsUrl, Json(CreateBody("s-open")));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        // Act: null means "no If-Match was sent".
        using var response = await host.Client.PostAsync($"{sessionsUrl}/s-open/moves", Json(MoveBody(movedStateJson, "null")));
        var returned = await response.Content.ReadFromJsonAsync<JsonNode>();
        var stored = await GetStoredAsync(host.Client, "s-open");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, returned!["version"]!.GetValue<long>());
        Assert.Equal(1, stored["version"]!.GetValue<long>());
    }

    [Fact]
    public async Task Version_is_a_concurrency_token_so_a_write_based_on_an_old_load_is_refused()
    {
        // Arrange: two contexts (two requests) load the same row at version 0.
        await using var host = await StoreHost.StartMigratedAsync(trainingFailures: false);
        using var created = await host.Client.PostAsync(sessionsUrl, Json(CreateBody("s-token")));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var scopeOne = host.Services.CreateScope();
        using var scopeTwo = host.Services.CreateScope();
        var dbOne = scopeOne.ServiceProvider.GetRequiredService<GameDb>();
        var dbTwo = scopeTwo.ServiceProvider.GetRequiredService<GameDb>();
        var rowOne = await dbOne.Sessions.SingleAsync(s => s.SessionId == "s-token");
        var rowTwo = await dbTwo.Sessions.SingleAsync(s => s.SessionId == "s-token");

        // Act: the second one saves first (version 1); the first one then tries to save its own version 1.
        // The property is named by text so this test also compiles before the property exists (RED).
        rowTwo.StateJson = movedStateJson;
        dbTwo.Entry(rowTwo).Property("Version").CurrentValue = 1L;
        await dbTwo.SaveChangesAsync();
        rowOne.StateJson = movedTwiceStateJson;
        dbOne.Entry(rowOne).Property("Version").CurrentValue = 1L;

        // Assert: the database refuses the late write, so the first writer's state never lands.
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => dbOne.SaveChangesAsync());
        var stored = await GetStoredAsync(host.Client, "s-token");
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(movedStateJson), stored["state"]));
    }

    [Fact]
    public async Task Old_schema_model_update_leaves_version_unchanged()
    {
        // Arrange: a stored session at version 1 (one saved move).
        await using var host = await StoreHost.StartMigratedAsync(trainingFailures: false);
        using var created = await host.Client.PostAsync(sessionsUrl, Json(CreateBody("s-old-v")));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var moved = await host.Client.PostAsync($"{sessionsUrl}/s-old-v/moves", Json(MoveBody(movedStateJson, "0")));
        Assert.Equal(HttpStatusCode.OK, moved.StatusCode);
        var options = new DbContextOptionsBuilder<OldSchemaDb>().UseSqlite($"Data Source={host.DatabasePath}").Options;

        // Act: the previous image (which knows nothing of Version) rewrites the state.
        await using (var oldDb = new OldSchemaDb(options))
        {
            var row = await oldDb.Sessions.SingleAsync(s => s.SessionId == "s-old-v");
            row.StateJson = movedTwiceStateJson;
            await oldDb.SaveChangesAsync();
        }

        // Assert: its write took effect and the version is still 1 (the new image can detect nothing, but nothing broke).
        var stored = await GetStoredAsync(host.Client, "s-old-v");
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(movedTwiceStateJson), stored["state"]));
        Assert.Equal(1, stored["version"]!.GetValue<long>());
    }

    // The previous image's view of the table: only the three supplied columns.
    private sealed class OldSchemaRow
    {
        public string SessionId { get; set; } = "";
        public string BoardId { get; set; } = "";
        public string StateJson { get; set; } = "";
    }

    private sealed class OldSchemaDb(DbContextOptions<OldSchemaDb> options) : DbContext(options)
    {
        public DbSet<OldSchemaRow> Sessions => Set<OldSchemaRow>();

        protected override void OnModelCreating(ModelBuilder model)
        {
            model.Entity<OldSchemaRow>(row =>
            {
                row.ToTable("Sessions");
                row.HasKey(s => s.SessionId);
            });
        }
    }
}
