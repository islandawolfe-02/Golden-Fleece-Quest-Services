using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Academy.SessionStore.Tests;

/// <summary>
/// Step 10 (M4): the session-store keeps an Idempotency-Key with the move it belongs to. The same key and the same
/// request fingerprint replays the stored answer and writes nothing; another fingerprint or session is 422; the key
/// row and the move are one transaction; a key older than 24 hours behaves like a new key and its row is deleted on
/// the next write. Expected values are written by hand.
/// </summary>
public class IdempotencyStorageTests
{
    private const string sessionsUrl = "/internal/sessions";
    private const string idempotencyUrl = "/internal/idempotency";
    private const string replayedHeader = "Idempotent-Replayed";

    // SHA-256 of "move:east" and of "move:south" (sha256sum, computed outside the code under test).
    private const string hashEast = "94889f4f28d11ccc9288277c2d3b09d657421e81393d142e38b902699d853cbd";
    private const string hashSouth = "f4c25728b53fab4ecaf2eaad4443d3df19ca28801247ec454f5008836ffaf75e";

    private const string startStateJson = """{"position":{"x":0,"y":0},"movesRemaining":6,"score":0,"collected":[],"status":"playing"}""";
    private const string firstMoveStateJson = """{"position":{"x":1,"y":0},"movesRemaining":5,"score":0,"collected":[],"status":"playing"}""";
    private const string secondMoveStateJson = """{"position":{"x":2,"y":0},"movesRemaining":4,"score":10,"collected":["t1"],"status":"playing"}""";
    private const string thirdMoveStateJson = """{"position":{"x":2,"y":1},"movesRemaining":3,"score":10,"collected":["t1"],"status":"playing"}""";

    // The stored answer is any text; the store never reads inside it.
    private const string firstAnswer = """{"note":"first answer"}""";

    private static readonly DateTimeOffset startOfTest = new(2026, 11, 29, 8, 0, 0, TimeSpan.Zero);

    private static StringContent Json(string json)
    {
        return new StringContent(json, Encoding.UTF8, "application/json");
    }

    private static async Task CreateSessionAsync(HttpClient client, string id)
    {
        var body = "{\"sessionId\":\"" + id + "\",\"boardId\":\"reference\",\"state\":" + startStateJson + ",\"board\":" + TestBoards.referenceJson + ",\"failAfterWrite\":false}";
        using var response = await client.PostAsync(sessionsUrl, Json(body));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    // The key record as the game-api sends it; the answer text is JSON-escaped into a string.
    private static string KeyJson(string key, string hash, string answer = firstAnswer)
    {
        var escaped = answer.Replace("\"", "\\\"");
        return "{\"key\":\"" + key + "\",\"bodyHash\":\"" + hash + "\",\"responseStatus\":200,\"responseBody\":\"" + escaped + "\"}";
    }

    private static async Task<HttpResponseMessage> SaveAsync(HttpClient client, string id, string stateJson, long expectedVersion, string? keyJson, bool failAfterWrite = false)
    {
        var key = keyJson ?? "null";
        var body = "{\"state\":" + stateJson + ",\"failAfterWrite\":" + (failAfterWrite ? "true" : "false") + ",\"expectedVersion\":" + expectedVersion + ",\"idempotency\":" + key + "}";
        return await client.PostAsync($"{sessionsUrl}/{id}/moves", Json(body));
    }

    private static async Task<JsonNode> GetStoredAsync(HttpClient client, string id)
    {
        using var response = await client.GetAsync($"{sessionsUrl}/{id}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonNode>())!;
    }

    private static async Task<long> CountKeyRowsAsync(StoreHost host, string whereClause)
    {
        await using var connection = new SqliteConnection($"Data Source={host.DatabasePath}");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM IdempotencyKeys WHERE " + whereClause;
        return (long)(await command.ExecuteScalarAsync())!;
    }

    private static bool IsReplay(HttpResponseMessage response)
    {
        return response.Headers.TryGetValues(replayedHeader, out var values) && values.Single() == "true";
    }

    [Fact]
    public async Task Save_with_a_key_stores_the_key_row_and_GET_returns_it()
    {
        // Arrange
        await using var host = await StoreHost.StartMigratedAsync(trainingFailures: false);
        await CreateSessionAsync(host.Client, "s-key");

        // Act
        using var saved = await SaveAsync(host.Client, "s-key", firstMoveStateJson, 0, KeyJson("click-1", hashEast));
        using var found = await host.Client.GetAsync($"{idempotencyUrl}/click-1");
        var record = await found.Content.ReadFromJsonAsync<JsonNode>();

        // Assert: the key points at the session, the fingerprint, the answer and the version the move produced.
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.False(IsReplay(saved));
        Assert.Equal(HttpStatusCode.OK, found.StatusCode);
        Assert.Equal("s-key", record!["sessionId"]!.GetValue<string>());
        Assert.Equal(hashEast, record["bodyHash"]!.GetValue<string>());
        Assert.Equal(200, record["responseStatus"]!.GetValue<int>());
        Assert.Equal(firstAnswer, record["responseBody"]!.GetValue<string>());
        Assert.Equal(1, record["resultVersion"]!.GetValue<long>());
    }

    [Fact]
    public async Task Same_key_and_same_fingerprint_replays_the_stored_answer_and_writes_nothing()
    {
        // Arrange: the first save with the key (version 1).
        await using var host = await StoreHost.StartMigratedAsync(trainingFailures: false);
        await CreateSessionAsync(host.Client, "s-replay");
        using var first = await SaveAsync(host.Client, "s-replay", firstMoveStateJson, 0, KeyJson("click-2", hashEast));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        // Act: the same key and fingerprint again (even with a different state and version, which must be ignored).
        using var second = await SaveAsync(host.Client, "s-replay", secondMoveStateJson, 1, KeyJson("click-2", hashEast, "{\"note\":\"second answer\"}"));
        var replay = await second.Content.ReadFromJsonAsync<JsonNode>();
        var stored = await GetStoredAsync(host.Client, "s-replay");

        // Assert: 200 with the replay header and the FIRST answer; the stored session is still the first move at version 1.
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.True(IsReplay(second));
        Assert.Equal(firstAnswer, replay!["responseBody"]!.GetValue<string>());
        Assert.Equal(1, replay["resultVersion"]!.GetValue<long>());
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(firstMoveStateJson), stored["state"]));
        Assert.Equal(1, stored["version"]!.GetValue<long>());
    }

    [Fact]
    public async Task Same_key_with_another_fingerprint_returns_422_and_writes_nothing()
    {
        // Arrange
        await using var host = await StoreHost.StartMigratedAsync(trainingFailures: false);
        await CreateSessionAsync(host.Client, "s-reuse");
        using var first = await SaveAsync(host.Client, "s-reuse", firstMoveStateJson, 0, KeyJson("click-3", hashEast));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        // Act: the same key for another request (south, not east).
        using var second = await SaveAsync(host.Client, "s-reuse", secondMoveStateJson, 1, KeyJson("click-3", hashSouth));
        var error = await second.Content.ReadFromJsonAsync<JsonNode>();
        var stored = await GetStoredAsync(host.Client, "s-reuse");

        // Assert
        Assert.Equal(HttpStatusCode.UnprocessableEntity, second.StatusCode);
        Assert.Equal("IDEMPOTENCY_KEY_REUSED", error!["code"]!.GetValue<string>());
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(firstMoveStateJson), stored["state"]));
        Assert.Equal(1, stored["version"]!.GetValue<long>());
    }

    [Fact]
    public async Task Same_key_on_another_session_returns_422_and_writes_nothing()
    {
        // Arrange: the key belongs to session A.
        await using var host = await StoreHost.StartMigratedAsync(trainingFailures: false);
        await CreateSessionAsync(host.Client, "s-a");
        await CreateSessionAsync(host.Client, "s-b");
        using var first = await SaveAsync(host.Client, "s-a", firstMoveStateJson, 0, KeyJson("click-4", hashEast));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        // Act: session B uses the same key, with the same fingerprint.
        using var second = await SaveAsync(host.Client, "s-b", firstMoveStateJson, 0, KeyJson("click-4", hashEast));
        var stored = await GetStoredAsync(host.Client, "s-b");

        // Assert: refused, and B is still at the start with version 0.
        Assert.Equal(HttpStatusCode.UnprocessableEntity, second.StatusCode);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(startStateJson), stored["state"]));
        Assert.Equal(0, stored["version"]!.GetValue<long>());
    }

    [Fact]
    public async Task Failure_after_the_write_leaves_neither_the_move_nor_the_key()
    {
        // Arrange: the store's own training failure is on, so a save can fail after its SQL ran.
        await using var host = await StoreHost.StartMigratedAsync(trainingFailures: true);
        await CreateSessionAsync(host.Client, "s-atomic");

        // Act
        using var response = await SaveAsync(host.Client, "s-atomic", firstMoveStateJson, 0, KeyJson("click-5", hashEast), failAfterWrite: true);
        var stored = await GetStoredAsync(host.Client, "s-atomic");
        using var found = await host.Client.GetAsync($"{idempotencyUrl}/click-5");

        // Assert: one transaction, so both are rolled back together.
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(startStateJson), stored["state"]));
        Assert.Equal(0, stored["version"]!.GetValue<long>());
        Assert.Equal(HttpStatusCode.NotFound, found.StatusCode);
    }

    [Fact]
    public async Task Stale_save_stores_no_key()
    {
        // Arrange
        await using var host = await StoreHost.StartMigratedAsync(trainingFailures: false);
        await CreateSessionAsync(host.Client, "s-stale");

        // Act: expected version 5, but the stored version is 0.
        using var response = await SaveAsync(host.Client, "s-stale", firstMoveStateJson, 5, KeyJson("click-6", hashEast));
        using var found = await host.Client.GetAsync($"{idempotencyUrl}/click-6");

        // Assert
        Assert.Equal(HttpStatusCode.PreconditionFailed, response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, found.StatusCode);
    }

    [Fact]
    public async Task Key_older_than_24_hours_is_treated_as_new_and_its_row_is_deleted_on_the_next_write()
    {
        // Arrange: key A is stored at time zero, key B 23 hours later.
        var clock = new FixedClock(startOfTest);
        await using var host = await StoreHost.StartMigratedAsync(trainingFailures: false, clock);
        await CreateSessionAsync(host.Client, "s-expiry");
        using var saveA = await SaveAsync(host.Client, "s-expiry", firstMoveStateJson, 0, KeyJson("key-a", hashEast));
        clock.Advance(TimeSpan.FromHours(23));
        using var saveB = await SaveAsync(host.Client, "s-expiry", secondMoveStateJson, 1, KeyJson("key-b", hashEast));
        Assert.Equal(HttpStatusCode.OK, saveA.StatusCode);
        Assert.Equal(HttpStatusCode.OK, saveB.StatusCode);

        // Act: 25 hours after A (2 after B), A is older than 24 hours, B is not. A is used again with another fingerprint.
        clock.Advance(TimeSpan.FromHours(2));
        using var findA = await host.Client.GetAsync($"{idempotencyUrl}/key-a");
        using var findB = await host.Client.GetAsync($"{idempotencyUrl}/key-b");
        using var saveAgain = await SaveAsync(host.Client, "s-expiry", thirdMoveStateJson, 2, KeyJson("key-a", hashSouth));
        var rowsForA = await CountKeyRowsAsync(host, "IdempotencyKey = 'key-a'");
        var rowsForAWithOldHash = await CountKeyRowsAsync(host, "IdempotencyKey = 'key-a' AND BodyHash = '" + hashEast + "'");
        var allRows = await CountKeyRowsAsync(host, "1 = 1");

        // Assert: the old A reads as unknown, B is still known; reusing A is a new move (200, not 422, not a replay);
        // the old A row is gone (one row for A, with the new fingerprint), and B stays: two rows in all.
        Assert.Equal(HttpStatusCode.NotFound, findA.StatusCode);
        Assert.Equal(HttpStatusCode.OK, findB.StatusCode);
        Assert.Equal(HttpStatusCode.OK, saveAgain.StatusCode);
        Assert.False(IsReplay(saveAgain));
        Assert.Equal(1, rowsForA);
        Assert.Equal(0, rowsForAWithOldHash);
        Assert.Equal(2, allRows);
    }

    [Fact]
    public async Task Idempotency_table_is_ignored_by_the_old_schema_model()
    {
        // Arrange: a session with one saved move and its key row.
        await using var host = await StoreHost.StartMigratedAsync(trainingFailures: false);
        await CreateSessionAsync(host.Client, "s-old-model");
        using var saved = await SaveAsync(host.Client, "s-old-model", firstMoveStateJson, 0, KeyJson("click-7", hashEast));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var options = new DbContextOptionsBuilder<OldSchemaDb>().UseSqlite($"Data Source={host.DatabasePath}").Options;

        // Act: the previous image (which knows no key table) rewrites the state.
        await using (var oldDb = new OldSchemaDb(options))
        {
            var row = await oldDb.Sessions.SingleAsync(s => s.SessionId == "s-old-model");
            row.StateJson = secondMoveStateJson;
            await oldDb.SaveChangesAsync();
        }

        // Assert: its write worked and the key row is untouched.
        var stored = await GetStoredAsync(host.Client, "s-old-model");
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(secondMoveStateJson), stored["state"]));
        Assert.Equal(1, await CountKeyRowsAsync(host, "IdempotencyKey = 'click-7'"));
    }

    [Theory]
    [InlineData("bad key", hashEast)]
    [InlineData("click-8", "not-a-hash")]
    [InlineData("", hashEast)]
    public async Task Unsafe_key_or_bad_fingerprint_returns_400_and_writes_nothing(string key, string hash)
    {
        // Arrange
        await using var host = await StoreHost.StartMigratedAsync(trainingFailures: false);
        await CreateSessionAsync(host.Client, "s-bad-key");

        // Act
        using var response = await SaveAsync(host.Client, "s-bad-key", firstMoveStateJson, 0, KeyJson(key, hash));
        var stored = await GetStoredAsync(host.Client, "s-bad-key");

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, stored["version"]!.GetValue<long>());
    }

    [Fact]
    public async Task Unknown_key_returns_404_and_an_unsafe_key_in_the_path_returns_400()
    {
        // Arrange
        await using var host = await StoreHost.StartMigratedAsync(trainingFailures: false);

        // Act
        using var unknown = await host.Client.GetAsync($"{idempotencyUrl}/never-used");
        using var unsafeKey = await host.Client.GetAsync($"{idempotencyUrl}/bad%20key");

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, unsafeKey.StatusCode);
    }

    // The previous image's view of the Sessions table: only the three supplied columns.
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
