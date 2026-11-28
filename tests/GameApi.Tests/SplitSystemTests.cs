using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Xunit;

namespace Academy.Api.Tests;

/// <summary>
/// Step 4: game-api keeps no sessions of its own. Every create, load and save goes to the session-store, and a
/// rejection never reaches the store's write routes (criteria 1 to 3 through the split).
/// </summary>
public class SplitSystemTests
{
    private const string sessionsUrl = "/api/sessions";
    private const string storeSessionsUrl = "/internal/sessions";
    private const string requestIdHeader = "X-Request-Id";
    private const string trainingFailureHeader = "X-Training-Failure";

    private static StringContent Json(string json)
    {
        return new StringContent(json, Encoding.UTF8, "application/json");
    }

    private static async Task<JsonNode> ReadJsonAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadFromJsonAsync<JsonNode>();
        return body!;
    }

    private static async Task<string> CreateSessionAsync(SplitHost host, string? requestId = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, sessionsUrl) { Content = Json("{\"boardId\":\"reference\"}") };
        if (requestId is not null)
        {
            request.Headers.Add(requestIdHeader, requestId);
        }

        using var response = await host.Game.SendAsync(request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await ReadJsonAsync(response);
        return body["sessionId"]!.GetValue<string>();
    }

    private static async Task<HttpResponseMessage> MoveAsync(SplitHost host, string id, string direction, string? requestId = null, bool failAfterWrite = false)
    {
        var json = "{\"type\":\"move\",\"direction\":\"" + direction + "\"}";
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{sessionsUrl}/{id}/actions") { Content = Json(json) };
        if (requestId is not null)
        {
            request.Headers.Add(requestIdHeader, requestId);
        }

        if (failAfterWrite)
        {
            request.Headers.Add(trainingFailureHeader, "after-write");
        }

        return await host.Game.SendAsync(request);
    }

    private static async Task<JsonNode> ReadStoredAsync(SplitHost host, string id)
    {
        using var response = await host.Store.GetAsync($"{storeSessionsUrl}/{id}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadJsonAsync(response);
    }

    [Fact]
    public async Task Move_is_saved_through_the_store_client_and_a_new_GET_agrees()
    {
        // Arrange
        await using var host = await SplitHost.StartAsync();
        var id = await CreateSessionAsync(host);

        // Act: East from (0,0) on the reference board is legal.
        using var moved = await MoveAsync(host, id, "east");
        var movedBody = await ReadJsonAsync(moved);
        using var later = await host.Game.GetAsync($"{sessionsUrl}/{id}");
        var laterBody = await ReadJsonAsync(later);
        var stored = await ReadStoredAsync(host, id);

        // Assert: the response, a new GET and the store itself all say the same, with literal expected values.
        Assert.Equal(HttpStatusCode.OK, moved.StatusCode);
        Assert.True(JsonNode.DeepEquals(movedBody, laterBody));
        Assert.Equal(1, stored["state"]!["position"]!["x"]!.GetValue<int>());
        Assert.Equal(0, stored["state"]!["position"]!["y"]!.GetValue<int>());
        Assert.Equal(5, stored["state"]!["movesRemaining"]!.GetValue<int>());
        Assert.Equal("playing", stored["state"]!["status"]!.GetValue<string>());
    }

    [Fact]
    public async Task Store_SAVE_FAILED_becomes_500_SAVE_FAILED_and_GET_is_unchanged()
    {
        // Arrange: one accepted move first, so there is a confirmed state to compare with.
        await using var host = await SplitHost.StartAsync();
        var id = await CreateSessionAsync(host);
        using var first = await MoveAsync(host, id, "east");
        var confirmed = await ReadJsonAsync(first);

        // Act: ask for the store's teaching failure (after the write, before the commit).
        using var failed = await MoveAsync(host, id, "east", requestId: "req-step4-fail", failAfterWrite: true);
        var failedBody = await ReadJsonAsync(failed);
        using var later = await host.Game.GetAsync($"{sessionsUrl}/{id}");
        var laterBody = await ReadJsonAsync(later);

        // Assert: 500 SAVE_FAILED carries game-api's own request id, and nothing stored changed.
        Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
        Assert.Equal("SAVE_FAILED", failedBody["code"]!.GetValue<string>());
        Assert.Equal("req-step4-fail", failedBody["requestId"]!.GetValue<string>());
        Assert.True(JsonNode.DeepEquals(confirmed, laterBody));
    }

    [Fact]
    public async Task Store_client_forwards_the_request_id()
    {
        // Arrange
        await using var host = await SplitHost.StartAsync();

        // Act
        await CreateSessionAsync(host, requestId: "req-step4-forward");

        // Assert: the one call to the store (the create) carried the caller's request id.
        var call = Assert.Single(host.Recorder.Calls);
        Assert.Equal("POST", call.Method);
        Assert.Equal(storeSessionsUrl, call.Path);
        Assert.Equal("req-step4-forward", call.RequestId);
    }

    [Fact]
    public async Task Rejected_wall_move_never_reaches_the_store_write_route_and_GET_is_unchanged()
    {
        // Arrange: East puts the player at (1,0), so South is the wall at (1,1).
        await using var host = await SplitHost.StartAsync();
        var id = await CreateSessionAsync(host);
        using var east = await MoveAsync(host, id, "east");
        var confirmed = await ReadJsonAsync(east);
        var writesBefore = host.Recorder.Calls.Count(call => call.Method == "POST");

        // Act
        using var wall = await MoveAsync(host, id, "south");
        var wallBody = await ReadJsonAsync(wall);
        using var later = await host.Game.GetAsync($"{sessionsUrl}/{id}");
        var laterBody = await ReadJsonAsync(later);
        var writesAfter = host.Recorder.Calls.Count(call => call.Method == "POST");

        // Assert
        Assert.Equal(HttpStatusCode.Conflict, wall.StatusCode);
        Assert.Equal("ILLEGAL_ACTION", wallBody["code"]!.GetValue<string>());
        Assert.Equal(writesBefore, writesAfter);
        Assert.True(JsonNode.DeepEquals(confirmed, laterBody));
    }

    [Fact]
    public async Task Unknown_session_returns_404_NOT_FOUND_with_request_id()
    {
        // Arrange
        await using var host = await SplitHost.StartAsync();

        // Act
        using var response = await host.Game.GetAsync($"{sessionsUrl}/no-such-session");
        var body = await ReadJsonAsync(response);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("NOT_FOUND", body["code"]!.GetValue<string>());
        Assert.Equal(response.Headers.GetValues(requestIdHeader).Single(), body["requestId"]!.GetValue<string>());
    }

    [Fact]
    public async Task Session_id_ending_in_a_newline_is_404_and_never_reaches_the_store()
    {
        // Arrange: %0A is a newline after the route is decoded; the safe-id rule must refuse it.
        await using var host = await SplitHost.StartAsync();

        // Act
        using var response = await host.Game.GetAsync($"{sessionsUrl}/abc%0A");

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(host.Recorder.Calls);
    }

    [Fact]
    public async Task Response_has_a_board_field_and_no_seed_field()
    {
        // Arrange: the reference board, written by hand (3 by 3, wall (1,1), treasure t1 (2,0) worth 10, exit (2,2), 6 moves).
        const string referenceBoardJson = """{"id":"reference","name":"Reference treasure hunt","width":3,"height":3,"start":{"x":0,"y":0},"walls":[{"x":1,"y":1}],"treasures":[{"id":"t1","x":2,"y":0,"value":10}],"exit":{"x":2,"y":2},"initialMoves":6}""";
        await using var host = await SplitHost.StartAsync();

        // Act
        using var created = await host.Game.PostAsync(sessionsUrl, Json("{\"boardId\":\"reference\"}"));
        var createdBody = await ReadJsonAsync(created);
        var id = createdBody["sessionId"]!.GetValue<string>();
        using var later = await host.Game.GetAsync($"{sessionsUrl}/{id}");
        var laterBody = await ReadJsonAsync(later);
        var stored = await ReadStoredAsync(host, id);

        // Assert: the browser-facing create and GET, and the store, all carry the board and none carries a seed.
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(referenceBoardJson), createdBody["board"]));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(referenceBoardJson), laterBody["board"]));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(referenceBoardJson), stored["board"]));
        Assert.False(createdBody.AsObject().ContainsKey("seed"));
        Assert.False(laterBody.AsObject().ContainsKey("seed"));
        Assert.False(stored.AsObject().ContainsKey("seed"));
    }
}
