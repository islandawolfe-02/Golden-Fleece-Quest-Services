using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Academy.Api;
using Academy.Shared;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;

namespace Academy.SessionStore.Tests;

/// <summary>
/// Step 3b: a trailing newline is not a safe id, only a real duplicate-key error counts as the create race,
/// and the id in the route is checked like the ids in the body.
/// </summary>
public class SessionStoreStep3bTests
{
    private const string sessionsUrl = "/internal/sessions";
    private const string startStateJson = """{"position":{"x":0,"y":0},"movesRemaining":6,"score":0,"collected":[],"status":"playing"}""";

    // SQLite result code 13 is SQLITE_FULL (disk full): a real failure that is not a duplicate id.
    private const int sqliteFullCode = 13;

    private static StringContent Json(string json)
    {
        return new StringContent(json, System.Text.Encoding.UTF8, "application/json");
    }

    [Theory]
    [InlineData("abc", true)]
    [InlineData("abc\n", false)]
    [InlineData("\n", false)]
    [InlineData("abc\r\n", false)]
    public void IsSafeId_rejects_a_trailing_newline(string value, bool expected)
    {
        // Act
        var result = LabHeaders.IsSafeId(value);

        // Assert
        Assert.Equal(expected, result);
    }

    [Fact]
    public async Task Create_with_a_session_id_ending_in_a_newline_returns_400_and_stores_nothing()
    {
        // Arrange: "\n" inside the JSON text is a newline after parsing.
        await using var host = await StoreHost.StartMigratedAsync(trainingFailures: false);
        var body = "{\"sessionId\":\"abc\\n\",\"boardId\":\"reference\",\"state\":" + startStateJson + ",\"board\":" + TestBoards.referenceJson + ",\"failAfterWrite\":false}";

        // Act
        using var response = await host.Client.PostAsync(sessionsUrl, Json(body));
        using var later = await host.Client.GetAsync($"{sessionsUrl}/abc");

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, later.StatusCode);
    }

    // Makes the insert fail with the given inner error, as a full disk or a readonly file would.
    private sealed class FailingWriteInterceptor(Exception inner) : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            throw new DbUpdateException("simulated write failure", inner);
        }
    }

    public static TheoryData<Exception> NonConstraintFailures()
    {
        return new TheoryData<Exception>
        {
            new SqliteException("database or disk is full", sqliteFullCode),
            new InvalidOperationException("not a database error"),
        };
    }

    [Theory]
    [MemberData(nameof(NonConstraintFailures))]
    public async Task Create_whose_write_fails_for_a_reason_other_than_a_duplicate_id_throws_instead_of_returning_false(Exception inner)
    {
        // Arrange
        await using var host = await StoreHost.StartMigratedAsync(trainingFailures: false);
        var options = new DbContextOptionsBuilder<GameDb>()
            .UseSqlite($"Data Source={host.DatabasePath}")
            .AddInterceptors(new FailingWriteInterceptor(inner))
            .Options;
        await using var db = new GameDb(options);
        var store = new SqliteStore(db, TimeProvider.System);
        var session = new StoredSession("s-001", "reference", JsonNode.Parse(startStateJson)!.Deserialize<Academy.Rules.GameState>(JsonOptions.Web)!, Academy.Shared.ReferenceBoard.Value);

        // Act and Assert: the error reaches the caller, so the error mapping can answer 500.
        await Assert.ThrowsAsync<DbUpdateException>(() => store.CreateAsync(session, seed: null, failAfterWrite: false));
    }

    [Fact]
    public async Task Get_with_an_unsafe_id_returns_400_INVALID_REQUEST()
    {
        // Arrange
        await using var host = await StoreHost.StartMigratedAsync(trainingFailures: false);

        // Act: %0A is a newline.
        using var response = await host.Client.GetAsync($"{sessionsUrl}/abc%0A");

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = (await response.Content.ReadFromJsonAsync<JsonNode>())!;
        Assert.Equal("INVALID_REQUEST", (string?)body["code"]);
    }

    [Fact]
    public async Task SaveMove_with_an_unsafe_id_returns_400_INVALID_REQUEST()
    {
        // Arrange
        await using var host = await StoreHost.StartMigratedAsync(trainingFailures: false);
        var moveBody = "{\"state\":" + startStateJson + ",\"failAfterWrite\":false}";

        // Act
        using var response = await host.Client.PostAsync($"{sessionsUrl}/abc%0A/moves", Json(moveBody));

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = (await response.Content.ReadFromJsonAsync<JsonNode>())!;
        Assert.Equal("INVALID_REQUEST", (string?)body["code"]);
    }
}
