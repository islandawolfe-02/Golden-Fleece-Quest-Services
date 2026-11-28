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
/// Step 5 (M2): the board is stored with the session, rows from the supplied schema still load, an older image's
/// model still works on the new database, and the seed is never returned. Expected values are written by hand.
/// </summary>
public class BoardStorageTests
{
    private const string sessionsUrl = "/internal/sessions";
    private const string initialMigration = "20261010222958_InitialSessions";
    private const string startStateJson = """{"position":{"x":0,"y":0},"movesRemaining":6,"score":0,"collected":[],"status":"playing"}""";
    private const string movedStateJson = """{"position":{"x":1,"y":0},"movesRemaining":5,"score":0,"collected":[],"status":"playing"}""";

    // Each state is wrong for the 4 by 4 board with 9 moves and walls (2,1) and (1,3) (TestBoards.smallFourByFourJson), for the reason given.
    public static TheoryData<string, string> StatesThatDoNotFitTheBoard => new()
    {
        { "position outside the board", """{"position":{"x":4,"y":0},"movesRemaining":9,"score":0,"collected":[],"status":"playing"}""" },
        { "negative position", """{"position":{"x":-1,"y":0},"movesRemaining":9,"score":0,"collected":[],"status":"playing"}""" },
        { "more moves than the board allows", """{"position":{"x":0,"y":0},"movesRemaining":10,"score":0,"collected":[],"status":"playing"}""" },
        { "negative moves", """{"position":{"x":0,"y":0},"movesRemaining":-1,"score":0,"collected":[],"status":"playing"}""" },
        { "negative score", """{"position":{"x":0,"y":0},"movesRemaining":9,"score":-10,"collected":[],"status":"playing"}""" },
        { "position on a wall (2,1)", """{"position":{"x":2,"y":1},"movesRemaining":9,"score":0,"collected":[],"status":"playing"}""" },
        { "position missing", """{"movesRemaining":9,"score":0,"collected":[],"status":"playing"}""" },
    };

    private static StringContent Json(string json)
    {
        return new StringContent(json, Encoding.UTF8, "application/json");
    }

    private static string CreateBody(string id, string boardId, string stateJson, string boardJson)
    {
        return "{\"sessionId\":\"" + id + "\",\"boardId\":\"" + boardId + "\",\"state\":" + stateJson + ",\"board\":" + boardJson + ",\"failAfterWrite\":false}";
    }

    private static async Task<JsonNode> GetStoredAsync(HttpClient client, string id)
    {
        using var response = await client.GetAsync($"{sessionsUrl}/{id}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonNode>())!;
    }

    // Applies the migrations up to (and including) the one named, the way an old image's database would look.
    private static async Task MigrateToAsync(StoreHost host, string targetMigration)
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDb>();
        await db.GetService<IMigrator>().MigrateAsync(targetMigration);
    }

    private static async Task RunSqlAsync(StoreHost host, string sql)
    {
        // Plain SQLite, not EF raw SQL: EF reads the braces of the JSON text as format placeholders.
        await using var connection = new SqliteConnection($"Data Source={host.DatabasePath}");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task Row_from_supplied_schema_loads_as_reference()
    {
        // Arrange: the database as the supplied image left it (M1 only), with one row inserted by raw SQL.
        await using var host = StoreHost.Start(trainingFailures: false);
        await MigrateToAsync(host, initialMigration);
        await RunSqlAsync(host, "INSERT INTO Sessions (SessionId, BoardId, StateJson) VALUES ('legacy-1', 'reference', '" + startStateJson + "')");
        var exitCode = await MigrateCommand.RunAsync(host.Services, TextWriter.Null, TextWriter.Null);

        // Act: every migration is now applied; load the old row.
        var stored = await GetStoredAsync(host.Client, "legacy-1");

        // Assert
        Assert.Equal(0, exitCode);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(TestBoards.referenceJson), stored["board"]));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(startStateJson), stored["state"]));
    }

    [Fact]
    public async Task New_session_stores_its_board_and_returns_it_after_a_restart()
    {
        // Arrange: a session on a board that is not the reference board.
        await using var host = await StoreHost.StartMigratedAsync(trainingFailures: false);
        using var created = await host.Client.PostAsync(
            sessionsUrl,
            Json(CreateBody("s-board", "test-4x4", TestBoards.fourByFourStartStateJson, TestBoards.smallFourByFourJson)));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        // Act: a new host on the same file, as after a pod restart.
        await host.RestartAsync();
        var stored = await GetStoredAsync(host.Client, "s-board");

        // Assert
        Assert.Equal("test-4x4", (string?)stored["boardId"]);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(TestBoards.smallFourByFourJson), stored["board"]));
    }

    [Fact]
    public async Task Old_schema_model_can_read_and_write_new_database()
    {
        // Arrange: a database at the newest schema holding a session with a stored board.
        await using var host = await StoreHost.StartMigratedAsync(trainingFailures: false);
        using var created = await host.Client.PostAsync(
            sessionsUrl,
            Json(CreateBody("s-old", "reference", startStateJson, TestBoards.referenceJson)));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var options = new DbContextOptionsBuilder<OldSchemaDb>().UseSqlite($"Data Source={host.DatabasePath}").Options;

        // Act: the previous image's model (only the three supplied columns) reads, updates and inserts.
        await using (var oldDb = new OldSchemaDb(options))
        {
            var row = await oldDb.Sessions.SingleAsync(s => s.SessionId == "s-old");
            row.StateJson = movedStateJson;
            oldDb.Sessions.Add(new OldSchemaRow { SessionId = "s-old-insert", BoardId = "reference", StateJson = startStateJson });
            await oldDb.SaveChangesAsync();
        }

        // Assert: the old write took effect, the old insert is readable, and the board of the updated row is untouched.
        var updated = await GetStoredAsync(host.Client, "s-old");
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(movedStateJson), updated["state"]));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(TestBoards.referenceJson), updated["board"]));
        var inserted = await GetStoredAsync(host.Client, "s-old-insert");
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(startStateJson), inserted["state"]));
    }

    [Fact]
    public async Task Model_matches_snapshot()
    {
        // Arrange: a database migrated by the committed migrations.
        await using var host = await StoreHost.StartMigratedAsync(trainingFailures: false);
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDb>();

        // Act
        var modelHasChangesNoMigrationCovers = db.Database.HasPendingModelChanges();

        // Assert: a change to SessionRow without a new migration would fail here.
        Assert.False(modelHasChangesNoMigrationCovers);
    }

    [Fact]
    public async Task Stored_seed_is_never_returned()
    {
        // Arrange: a row with a seed written straight into the new column (the generator writes it from step 8).
        await using var host = await StoreHost.StartMigratedAsync(trainingFailures: false);
        await RunSqlAsync(
            host,
            "INSERT INTO Sessions (SessionId, BoardId, StateJson, BoardJson, Seed) VALUES ('s-seed', 'reference', '" + startStateJson + "', '" + TestBoards.referenceJson + "', 123456789)");

        // Act
        var stored = await GetStoredAsync(host.Client, "s-seed");

        // Assert
        Assert.NotNull(stored["board"]);
        Assert.Null(stored["seed"]);
        Assert.DoesNotContain("123456789", stored.ToJsonString());
    }

    [Theory]
    [MemberData(nameof(StatesThatDoNotFitTheBoard))]
    public async Task Create_with_a_state_that_does_not_fit_the_board_is_400_and_stores_nothing(string reason, string stateJson)
    {
        // Arrange
        await using var host = await StoreHost.StartMigratedAsync(trainingFailures: false);

        // Act
        using var response = await host.Client.PostAsync(sessionsUrl, Json(CreateBody("s-bad", "test-4x4", stateJson, TestBoards.smallFourByFourJson)));
        using var later = await host.Client.GetAsync($"{sessionsUrl}/s-bad");

        // Assert
        Assert.True(response.StatusCode == HttpStatusCode.BadRequest, reason);
        Assert.Equal(HttpStatusCode.NotFound, later.StatusCode);
    }

    [Theory]
    [MemberData(nameof(StatesThatDoNotFitTheBoard))]
    public async Task Save_with_a_state_that_does_not_fit_the_board_is_400_and_the_stored_state_is_unchanged(string reason, string stateJson)
    {
        // Arrange
        await using var host = await StoreHost.StartMigratedAsync(trainingFailures: false);
        using var created = await host.Client.PostAsync(
            sessionsUrl,
            Json(CreateBody("s-keep", "test-4x4", TestBoards.fourByFourStartStateJson, TestBoards.smallFourByFourJson)));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var before = await GetStoredAsync(host.Client, "s-keep");

        // Act
        using var response = await host.Client.PostAsync($"{sessionsUrl}/s-keep/moves", Json("{\"state\":" + stateJson + ",\"failAfterWrite\":false}"));
        var after = await GetStoredAsync(host.Client, "s-keep");

        // Assert
        Assert.True(response.StatusCode == HttpStatusCode.BadRequest, reason);
        Assert.True(JsonNode.DeepEquals(before, after));
    }

    [Fact]
    public async Task Create_without_a_board_is_400_and_stores_nothing()
    {
        // Arrange
        await using var host = await StoreHost.StartMigratedAsync(trainingFailures: false);
        var body = "{\"sessionId\":\"s-nobd\",\"boardId\":\"reference\",\"state\":" + startStateJson + ",\"failAfterWrite\":false}";

        // Act
        using var response = await host.Client.PostAsync(sessionsUrl, Json(body));
        using var later = await host.Client.GetAsync($"{sessionsUrl}/s-nobd");

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, later.StatusCode);
    }

    [Fact]
    public async Task Create_with_a_board_whose_id_differs_from_the_boardId_is_400_and_stores_nothing()
    {
        // Arrange: the session says it plays "reference", but the board it carries is "test-4x4".
        await using var host = await StoreHost.StartMigratedAsync(trainingFailures: false);
        var body = CreateBody("s-mix", "reference", startStateJson, TestBoards.smallFourByFourJson);

        // Act
        using var response = await host.Client.PostAsync(sessionsUrl, Json(body));
        using var later = await host.Client.GetAsync($"{sessionsUrl}/s-mix");

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, later.StatusCode);
    }

    // The previous image's view of the table: only the three supplied columns (plan 3.5, "old schema model").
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
