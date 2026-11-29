using System.Diagnostics;
using System.Net;
using System.Text.Json;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Academy.Api;
using Academy.Boards;
using Academy.Rules;
using Academy.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;

namespace Academy.SessionStore.Tests;

/// <summary>
/// Step 3a: the review fixes for the session-store. Bad content type, a lost create race, a missing GAME_DB at
/// start, trust-boundary validation of the internal wire shapes, and the teaching failure being off by default.
/// </summary>
public class SessionStoreReviewFixTests
{
    private const string sessionId = "s-001";
    private const string sessionsUrl = "/internal/sessions";
    private const string startStateJson = """{"position":{"x":0,"y":0},"movesRemaining":6,"score":0,"collected":[],"status":"playing"}""";
    private const string movedStateJson = """{"position":{"x":1,"y":0},"movesRemaining":5,"score":0,"collected":[],"status":"playing"}""";

    // Enough time for a normal start-up failure; a service that wrongly keeps running is killed after this.
    private const int startupWaitMilliseconds = 20000;
    private const int missingDatabaseExitCode = 2;

    // Settings the service reads (plus the host's environment name); cleared so the test starts from a known state.
    private static readonly string[] strayEnvironmentNames = ["LAB_ENV", "RELEASE_LABEL", "TRAINING_FAILURES", "DOTNET_ENVIRONMENT"];

    private static StringContent Json(string json)
    {
        return new StringContent(json, System.Text.Encoding.UTF8, "application/json");
    }

    private static string CreateBody(string id, string board, string stateJson)
    {
        return "{\"sessionId\":\"" + id + "\",\"boardId\":\"" + board + "\",\"state\":" + stateJson + ",\"board\":" + TestBoards.referenceJson + ",\"failAfterWrite\":false}";
    }

    private static string MoveBody(string stateJson)
    {
        return "{\"state\":" + stateJson + ",\"failAfterWrite\":false}";
    }

    private static string StateWith(string status, string collectedJson)
    {
        return "{\"position\":{\"x\":0,\"y\":0},\"movesRemaining\":6,\"score\":0,\"collected\":" + collectedJson + ",\"status\":\"" + status + "\"}";
    }

    private static async Task<JsonNode> GetStoredAsync(HttpClient client, string id)
    {
        using var response = await client.GetAsync($"{sessionsUrl}/{id}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonNode>())!;
    }

    private static async Task AssertInvalidRequestAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = (await response.Content.ReadFromJsonAsync<JsonNode>())!;
        Assert.Equal("INVALID_REQUEST", (string?)body["code"]);
    }

    // A body with no Content-Type header at all, or with a stated type.
    private static ByteArrayContent Typed(string body, string? mediaType)
    {
        var content = new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes(body));
        if (mediaType is not null)
        {
            content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(mediaType);
        }

        return content;
    }

    // (a) ------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("text/plain")]
    [InlineData(null)]
    public async Task Create_without_a_JSON_content_type_returns_400_and_stores_nothing(string? mediaType)
    {
        // Arrange
        await using var host = await StoreHost.StartMigratedAsync(trainingFailures: false);

        // Act
        using var response = await host.Client.PostAsync(sessionsUrl, Typed(CreateBody(sessionId, "reference", startStateJson), mediaType));
        using var later = await host.Client.GetAsync($"{sessionsUrl}/{sessionId}");

        // Assert
        await AssertInvalidRequestAsync(response);
        Assert.Equal(HttpStatusCode.NotFound, later.StatusCode);
    }

    [Theory]
    [InlineData("text/plain")]
    [InlineData(null)]
    public async Task SaveMove_without_a_JSON_content_type_returns_400_and_the_stored_state_is_unchanged(string? mediaType)
    {
        // Arrange
        await using var host = await StoreHost.StartMigratedAsync(trainingFailures: false);
        using var created = await host.Client.PostAsync(sessionsUrl, Json(CreateBody(sessionId, "reference", startStateJson)));

        // Act
        using var response = await host.Client.PostAsync($"{sessionsUrl}/{sessionId}/moves", Typed(MoveBody(movedStateJson), mediaType));
        var stored = await GetStoredAsync(host.Client, sessionId);

        // Assert
        await AssertInvalidRequestAsync(response);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(startStateJson), stored["state"]));
    }

    // (b) ------------------------------------------------------------------------------------------------

    // shortcut: the rival insert shares the store's one connection; a second real connection would be a truer race, add one if this test is ever flaky or doubted.
    // Simulates the lost race: just before the store writes its row, another writer inserts the same id.
    // The insert runs on the same connection and transaction, so the result is the same on every run.
    private sealed class InsertRivalRowInterceptor : SaveChangesInterceptor
    {
        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            await eventData.Context!.Database.ExecuteSqlRawAsync(
                "INSERT INTO Sessions (SessionId, BoardId, StateJson) VALUES ('s-001', 'rival-board', 'rival-state')", cancellationToken);
            return result;
        }
    }

    [Fact]
    public async Task Create_that_loses_the_race_for_an_existing_id_returns_false_instead_of_throwing()
    {
        // Arrange: the AnyAsync check passes (no row yet), then the rival row appears, then the insert collides.
        await using var host = await StoreHost.StartMigratedAsync(trainingFailures: false);
        var options = new DbContextOptionsBuilder<GameDb>()
            .UseSqlite($"Data Source={host.DatabasePath}")
            .AddInterceptors(new InsertRivalRowInterceptor())
            .Options;
        await using var db = new GameDb(options);
        var store = new SqliteStore(db, TimeProvider.System);
        var session = new StoredSession(sessionId, "reference", JsonNode.Parse(startStateJson)!.Deserialize<Academy.Rules.GameState>(JsonOptions.Web)!, Academy.Shared.ReferenceBoard.Value);

        // Act
        var created = await store.CreateAsync(session, seed: null, failAfterWrite: false);
        using var later = await host.Client.GetAsync($"{sessionsUrl}/{sessionId}");

        // Assert
        Assert.Equal(CreateOutcome.AlreadyExists, created);
        // The simulated rival shares the store's transaction, so it is rolled back too: nothing is left behind.
        Assert.Equal(HttpStatusCode.NotFound, later.StatusCode);
    }

    // (c) ------------------------------------------------------------------------------------------------

    private static (int ExitCode, string Error) RunServiceWithoutGameDb(string? gameDbValue)
    {
        var dllPath = Path.Combine(AppContext.BaseDirectory, "SessionStore.dll");
        var start = new ProcessStartInfo("dotnet", $"\"{dllPath}\"")
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };
        // Start from a clean environment: a stray setting on the developer's machine must not change this test.
        foreach (var name in strayEnvironmentNames)
        {
            start.Environment.Remove(name);
        }

        foreach (var name in start.Environment.Keys.Where(key => key.StartsWith("ASPNETCORE_", StringComparison.Ordinal)).ToList())
        {
            start.Environment.Remove(name);
        }

        start.Environment.Remove("GAME_DB");
        if (gameDbValue is not null)
        {
            start.Environment["GAME_DB"] = gameDbValue;
        }

        // Port 0 so a service that wrongly starts cannot clash with another one.
        start.Environment["ASPNETCORE_URLS"] = "http://127.0.0.1:0";
        using var process = Process.Start(start)!;
        var errorTask = process.StandardError.ReadToEndAsync();
        var outputTask = process.StandardOutput.ReadToEndAsync();
        if (!process.WaitForExit(startupWaitMilliseconds))
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit();
            outputTask.Wait();
            return (-1, "still running after the wait: it did not fail fast");
        }

        // Wait for both reads to finish before the process object is disposed.
        outputTask.Wait();
        return (process.ExitCode, errorTask.Result);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Service_without_GAME_DB_exits_at_start_with_a_message_naming_GAME_DB(string? gameDb)
    {
        // Act
        var (exitCode, error) = RunServiceWithoutGameDb(gameDb);

        // Assert
        Assert.Equal(missingDatabaseExitCode, exitCode);
        Assert.Contains("GAME_DB", error);
    }

    // (d) ------------------------------------------------------------------------------------------------

    public static TheoryData<string, string, string> BadCreateShapes()
    {
        return new TheoryData<string, string, string>
        {
            { "s-002", "reference", StateWith("exploding", "[]") },
            { "s-002", "reference", StateWith("playing", "[null]") },
            { "s-002", "reference", StateWith("playing", "[\"\"]") },
            { "s-002", "reference", StateWith("playing", "[\"  \"]") },
            { "bad id with spaces", "reference", startStateJson },
            { new string('a', 65), "reference", startStateJson },
            { "s-002", "bad/board", startStateJson },
            { "s-002", new string('b', 65), startStateJson },
        };
    }

    [Theory]
    [MemberData(nameof(BadCreateShapes))]
    public async Task Create_with_an_invalid_field_returns_400_INVALID_REQUEST_and_stores_nothing(string id, string board, string stateJson)
    {
        // Arrange
        await using var host = await StoreHost.StartMigratedAsync(trainingFailures: false);

        // Act
        using var response = await host.Client.PostAsync(sessionsUrl, Json(CreateBody(id, board, stateJson)));
        using var later = await host.Client.GetAsync($"{sessionsUrl}/{id.Replace(' ', '-')}");

        // Assert
        await AssertInvalidRequestAsync(response);
        // An unsafe id (the 65-character one) now gets 400 on the lookup too, so the check is "never found", not "404".
        Assert.NotEqual(HttpStatusCode.OK, later.StatusCode);
    }

    [Theory]
    [InlineData("exploding", "[]")]
    [InlineData("playing", "[null]")]
    [InlineData("playing", "[\"\"]")]
    public async Task SaveMove_with_an_invalid_state_returns_400_and_the_stored_state_is_unchanged(string status, string collectedJson)
    {
        // Arrange
        await using var host = await StoreHost.StartMigratedAsync(trainingFailures: false);
        using var created = await host.Client.PostAsync(sessionsUrl, Json(CreateBody(sessionId, "reference", startStateJson)));

        // Act
        using var response = await host.Client.PostAsync($"{sessionsUrl}/{sessionId}/moves", Json(MoveBody(StateWith(status, collectedJson))));
        var stored = await GetStoredAsync(host.Client, sessionId);

        // Assert
        await AssertInvalidRequestAsync(response);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(startStateJson), stored["state"]));
    }

    [Theory]
    [InlineData("won")]
    [InlineData("lost")]
    public async Task Create_with_a_status_the_rules_use_is_accepted(string status)
    {
        // Arrange
        await using var host = await StoreHost.StartMigratedAsync(trainingFailures: false);

        // Act
        using var response = await host.Client.PostAsync(sessionsUrl, Json(CreateBody(sessionId, "reference", StateWith(status, "[\"t1\"]"))));

        // Assert
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    // (f) ------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Failure_flag_is_ignored_when_TRAINING_FAILURES_is_not_set_at_all()
    {
        // Arrange: no TRAINING_FAILURES setting, the default of a real deployment.
        await using var host = await StoreHost.StartMigratedWithoutTrainingFailuresSettingAsync();
        using var created = await host.Client.PostAsync(sessionsUrl, Json(CreateBody(sessionId, "reference", startStateJson)));
        var withFlag = "{\"state\":" + movedStateJson + ",\"failAfterWrite\":true}";

        // Act
        using var saved = await host.Client.PostAsync($"{sessionsUrl}/{sessionId}/moves", Json(withFlag));
        var stored = await GetStoredAsync(host.Client, sessionId);

        // Assert
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(movedStateJson), stored["state"]));
    }

    private static GameState StateWith(IReadOnlyList<string>? collected)
    {
        return new GameState(new Position(0, 0), 6, 0, collected!, "playing");
    }

    [Fact]
    public void A_state_with_no_collected_list_does_not_fit_the_board()
    {
        var board = JsonSerializer.Deserialize<Board>(TestBoards.referenceJson, JsonOptions.Web)!;

        Assert.False(BoardChecks.StateFitsBoard(board, StateWith(null)));
    }

    [Fact]
    public void A_state_that_collected_an_id_that_is_not_a_treasure_on_the_board_does_not_fit()
    {
        var board = JsonSerializer.Deserialize<Board>(TestBoards.referenceJson, JsonOptions.Web)!;

        Assert.False(BoardChecks.StateFitsBoard(board, StateWith(["t9"])));
    }

    [Fact]
    public void A_state_that_collected_a_treasure_on_the_board_fits()
    {
        var board = JsonSerializer.Deserialize<Board>(TestBoards.referenceJson, JsonOptions.Web)!;

        Assert.True(BoardChecks.StateFitsBoard(board, StateWith(["t1"])));
    }
}
