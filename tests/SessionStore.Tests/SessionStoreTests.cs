using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Academy.SessionStore.Tests;

/// <summary>
/// The session-store service with the supplied behaviour only (step 3): create, load, save a move, migrate, health.
/// Expected values are literals written from the supplied reference board, not read back from the code.
/// </summary>
public class SessionStoreTests
{
    private const string sessionId = "s-001";
    private const string requestIdName = "X-Request-Id";
    private const string sessionsUrl = "/internal/sessions";
    private const string startStateJson = """{"position":{"x":0,"y":0},"movesRemaining":6,"score":0,"collected":[],"status":"playing"}""";
    private const string movedStateJson = """{"position":{"x":1,"y":0},"movesRemaining":5,"score":0,"collected":[],"status":"playing"}""";

    private static StringContent Json(string json)
    {
        return new StringContent(json, System.Text.Encoding.UTF8, "application/json");
    }

    private static string CreateBody(string id, bool failAfterWrite)
    {
        var flag = failAfterWrite ? "true" : "false";
        return "{\"sessionId\":\"" + id + "\",\"boardId\":\"reference\",\"state\":" + startStateJson + ",\"board\":" + TestBoards.referenceJson + ",\"failAfterWrite\":" + flag + "}";
    }

    private static string MoveBody(bool failAfterWrite)
    {
        var flag = failAfterWrite ? "true" : "false";
        return "{\"state\":" + movedStateJson + ",\"failAfterWrite\":" + flag + "}";
    }

    // The independent read: a plain GET of the stored session, parsed as JSON.
    private static async Task<JsonNode> GetStoredAsync(HttpClient client, string id)
    {
        using var response = await client.GetAsync($"{sessionsUrl}/{id}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonNode>())!;
    }

    private static async Task AssertErrorAsync(HttpResponseMessage response, HttpStatusCode status, string code, string requestId)
    {
        Assert.Equal(status, response.StatusCode);
        var body = (await response.Content.ReadFromJsonAsync<JsonNode>())!;
        Assert.Equal(code, (string?)body["code"]);
        Assert.Equal(requestId, (string?)body["requestId"]);
        Assert.Equal(requestId, response.Headers.GetValues(requestIdName).Single());
    }

    [Fact]
    public async Task Created_session_is_returned_unchanged_by_a_later_GET()
    {
        // Arrange
        await using var host = await StoreHost.StartMigratedAsync(trainingFailures: false);

        // Act
        using var created = await host.Client.PostAsync(sessionsUrl, Json(CreateBody(sessionId, false)));
        var stored = await GetStoredAsync(host.Client, sessionId);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal($"{sessionsUrl}/{sessionId}", created.Headers.Location?.OriginalString);
        Assert.Equal("reference", (string?)stored["boardId"]);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(startStateJson), stored["state"]));
    }

    [Fact]
    public async Task Saved_move_is_returned_by_a_later_GET()
    {
        // Arrange
        await using var host = await StoreHost.StartMigratedAsync(trainingFailures: false);
        using var created = await host.Client.PostAsync(sessionsUrl, Json(CreateBody(sessionId, false)));

        // Act
        using var saved = await host.Client.PostAsync($"{sessionsUrl}/{sessionId}/moves", Json(MoveBody(false)));
        var stored = await GetStoredAsync(host.Client, sessionId);

        // Assert
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(movedStateJson), stored["state"]));
    }

    [Fact]
    public async Task Failure_after_write_returns_SAVE_FAILED_and_GET_is_unchanged()
    {
        // Arrange: the store's own TRAINING_FAILURES=1 is on.
        await using var host = await StoreHost.StartMigratedAsync(trainingFailures: true);
        using var created = await host.Client.PostAsync(sessionsUrl, Json(CreateBody(sessionId, false)));
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{sessionsUrl}/{sessionId}/moves") { Content = Json(MoveBody(true)) };
        request.Headers.Add(requestIdName, "req-fail-001");

        // Act
        using var failed = await host.Client.SendAsync(request);
        var stored = await GetStoredAsync(host.Client, sessionId);

        // Assert: the written row was not committed, so the stored state is still the start state.
        await AssertErrorAsync(failed, HttpStatusCode.InternalServerError, "SAVE_FAILED", "req-fail-001");
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(startStateJson), stored["state"]));
    }

    [Fact]
    public async Task Failure_flag_is_ignored_when_the_store_has_training_failures_off()
    {
        // Arrange
        await using var host = await StoreHost.StartMigratedAsync(trainingFailures: false);
        using var created = await host.Client.PostAsync(sessionsUrl, Json(CreateBody(sessionId, false)));

        // Act
        using var saved = await host.Client.PostAsync($"{sessionsUrl}/{sessionId}/moves", Json(MoveBody(true)));
        var stored = await GetStoredAsync(host.Client, sessionId);

        // Assert
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(movedStateJson), stored["state"]));
    }

    [Fact]
    public async Task Unknown_session_returns_404_NOT_FOUND_with_request_id()
    {
        // Arrange
        await using var host = await StoreHost.StartMigratedAsync(trainingFailures: false);
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{sessionsUrl}/nope");
        request.Headers.Add(requestIdName, "req-404-001");

        // Act
        using var response = await host.Client.SendAsync(request);

        // Assert
        await AssertErrorAsync(response, HttpStatusCode.NotFound, "NOT_FOUND", "req-404-001");
    }

    [Fact]
    public async Task Move_for_unknown_session_returns_404_and_stores_nothing()
    {
        // Arrange
        await using var host = await StoreHost.StartMigratedAsync(trainingFailures: false);

        // Act
        using var response = await host.Client.PostAsync($"{sessionsUrl}/nope/moves", Json(MoveBody(false)));
        using var later = await host.Client.GetAsync($"{sessionsUrl}/nope");

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, later.StatusCode);
    }

    [Fact]
    public async Task Creating_an_existing_session_returns_409_SESSION_EXISTS_and_keeps_the_stored_state()
    {
        // Arrange
        await using var host = await StoreHost.StartMigratedAsync(trainingFailures: false);
        using var first = await host.Client.PostAsync(sessionsUrl, Json(CreateBody(sessionId, false)));
        using var moved = await host.Client.PostAsync($"{sessionsUrl}/{sessionId}/moves", Json(MoveBody(false)));
        using var request = new HttpRequestMessage(HttpMethod.Post, sessionsUrl) { Content = Json(CreateBody(sessionId, false)) };
        request.Headers.Add(requestIdName, "req-dup-001");

        // Act
        using var duplicate = await host.Client.SendAsync(request);
        var stored = await GetStoredAsync(host.Client, sessionId);

        // Assert
        await AssertErrorAsync(duplicate, HttpStatusCode.Conflict, "SESSION_EXISTS", "req-dup-001");
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(movedStateJson), stored["state"]));
    }

    [Theory]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("{\"sessionId\":\"s-002\",\"boardId\":\"reference\",\"state\":null,\"board\":" + TestBoards.referenceJson + ",\"failAfterWrite\":false}")]
    [InlineData("{\"sessionId\":\"\",\"boardId\":\"reference\",\"state\":{\"position\":{\"x\":0,\"y\":0},\"movesRemaining\":6,\"score\":0,\"collected\":[],\"status\":\"playing\"},\"board\":" + TestBoards.referenceJson + ",\"failAfterWrite\":false}")]
    [InlineData("{\"sessionId\":\"s-002\",\"boardId\":\"reference\",\"board\":" + TestBoards.referenceJson + ",\"failAfterWrite\":false}")]
    public async Task Malformed_create_body_returns_400_INVALID_REQUEST_and_stores_nothing(string body)
    {
        // Arrange
        await using var host = await StoreHost.StartMigratedAsync(trainingFailures: false);
        using var request = new HttpRequestMessage(HttpMethod.Post, sessionsUrl) { Content = Json(body) };
        request.Headers.Add(requestIdName, "req-bad-001");

        // Act
        using var response = await host.Client.SendAsync(request);
        using var later = await host.Client.GetAsync($"{sessionsUrl}/s-002");

        // Assert
        await AssertErrorAsync(response, HttpStatusCode.BadRequest, "INVALID_REQUEST", "req-bad-001");
        Assert.Equal(HttpStatusCode.NotFound, later.StatusCode);
    }

    [Fact]
    public async Task Migrate_prints_applied_then_no_pending()
    {
        // Arrange
        await using var host = StoreHost.Start(trainingFailures: false);
        var firstOutput = new StringWriter();
        var secondOutput = new StringWriter();

        // Act
        var firstExit = await MigrateCommand.RunAsync(host.Services, firstOutput, TextWriter.Null);
        var secondExit = await MigrateCommand.RunAsync(host.Services, secondOutput, TextWriter.Null);

        // Assert
        Assert.Equal(0, firstExit);
        Assert.Equal(0, secondExit);
        Assert.Equal(
            $"Applied migrations: 20261010222958_InitialSessions, 20261128181449_AddBoardJsonAndSeed, 20261129050627_AddVersion, 20261129053331_AddIdempotencyKeys\nDatabase: {host.DatabasePath}\n",
            firstOutput.ToString().ReplaceLineEndings("\n"));
        Assert.Equal(
            $"No pending migrations. Applied: 20261010222958_InitialSessions, 20261128181449_AddBoardJsonAndSeed, 20261129050627_AddVersion, 20261129053331_AddIdempotencyKeys\nDatabase: {host.DatabasePath}\n",
            secondOutput.ToString().ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task Migrate_without_a_database_setting_exits_2()
    {
        // Arrange: no GAME_DB at all.
        var configuration = new ConfigurationBuilder().Build();
        var services = new ServiceCollection().AddSingleton<IConfiguration>(configuration).BuildServiceProvider();
        var errorOutput = new StringWriter();

        // Act
        var exitCode = await MigrateCommand.RunAsync(services, TextWriter.Null, errorOutput);

        // Assert
        Assert.Equal(2, exitCode);
        Assert.Contains("--migrate needs GAME_DB=<absolute path>.", errorOutput.ToString());
    }

    [Fact]
    public async Task Health_is_503_when_the_Sessions_table_is_missing()
    {
        // Arrange: a database that was never migrated.
        await using var host = StoreHost.Start(trainingFailures: false);

        // Act
        using var response = await host.Client.GetAsync("/health");

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("Unhealthy: Sessions table unavailable (apply --migrate)", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Health_is_200_after_migration()
    {
        // Arrange
        await using var host = await StoreHost.StartMigratedAsync(trainingFailures: false);

        // Act
        using var response = await host.Client.GetAsync("/healthz");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync());
    }
}
