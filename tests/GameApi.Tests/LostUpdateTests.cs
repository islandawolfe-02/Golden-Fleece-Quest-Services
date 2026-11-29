using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace Academy.Api.Tests;

/// <summary>
/// Step 10 pre-fix (review of step 9): a move that carries no If-Match must still be saved against the version it
/// loaded, so two writers that loaded the same version cannot both win (a lost update).
/// </summary>
public class LostUpdateTests
{
    // East from the start of the reference board: position (1,0), 5 of 6 moves left, no treasure yet.
    private const string eastStateJson = """{"position":{"x":1,"y":0},"movesRemaining":5,"score":0,"collected":[],"status":"playing"}""";

    [Fact]
    public async Task Two_moves_without_If_Match_that_loaded_the_same_version_apply_once_and_the_second_gets_412()
    {
        // Arrange: a new session (version 0). Just before this request's save is sent, a rival writer (for example
        // a second game-api instance that loaded version 0 too) saves its own east move straight to the store.
        await using var host = await SplitHost.StartAsync();
        var id = await GameCalls.CreateSessionAsync(host, GameCalls.ReferenceBoardId);
        host.Recorder.BeforeNextWrite = async () =>
        {
            var rivalBody = "{\"state\":" + eastStateJson + ",\"failAfterWrite\":false,\"expectedVersion\":0}";
            using var rival = await host.Store.PostAsync($"/internal/sessions/{id}/moves", GameCalls.Json(rivalBody));
            Assert.Equal(HttpStatusCode.OK, rival.StatusCode);
        };

        // Act: our move, with no If-Match at all (as the supplied browser checker sends it).
        using var response = await GameCalls.MoveAsync(host, id, "east", requestId: "req-lost-update");
        var body = await GameCalls.ReadJsonAsync(response);
        using var after = await host.Game.GetAsync($"/api/sessions/{id}");
        var stored = await after.Content.ReadFromJsonAsync<JsonNode>();

        // Assert: the late writer is told 412 STALE_VERSION, and exactly one move is applied (version 1, 5 moves left).
        Assert.Equal(HttpStatusCode.PreconditionFailed, response.StatusCode);
        Assert.Equal("STALE_VERSION", body["code"]!.GetValue<string>());
        Assert.Equal("\"1\"", after.Headers.ETag?.ToString());
        Assert.Equal(5, stored!["state"]!["movesRemaining"]!.GetValue<int>());
    }
}
