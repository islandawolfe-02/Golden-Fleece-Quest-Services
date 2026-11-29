using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Xunit;

namespace Academy.Api.Tests;

/// <summary>
/// Small helpers for tests that play a game through the public side of <see cref="SplitHost"/>: create a session,
/// move, read it again. The independent GET is always a separate call, never the response of the move itself.
/// </summary>
internal static class GameCalls
{
    internal const string RandomBoardId = "random-7x7";
    internal const string ReferenceBoardId = "reference";

    private const string sessionsUrl = "/api/sessions";
    private const string requestIdHeader = "X-Request-Id";

    internal static StringContent Json(string json)
    {
        return new StringContent(json, Encoding.UTF8, "application/json");
    }

    internal static async Task<JsonNode> ReadJsonAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadFromJsonAsync<JsonNode>();
        return body!;
    }

    /// <summary>POST /api/sessions for the given board. The caller reads the status and body.</summary>
    internal static async Task<HttpResponseMessage> CreateAsync(SplitHost host, string boardId, string? requestId = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, sessionsUrl) { Content = Json("{\"boardId\":\"" + boardId + "\"}") };
        if (requestId is not null)
        {
            request.Headers.Add(requestIdHeader, requestId);
        }

        return await host.Game.SendAsync(request);
    }

    /// <summary>Creates a session that must succeed (201) and returns its session id.</summary>
    internal static async Task<string> CreateSessionAsync(SplitHost host, string boardId, string? requestId = null)
    {
        using var response = await CreateAsync(host, boardId, requestId);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await ReadJsonAsync(response);
        return body["sessionId"]!.GetValue<string>();
    }

    /// <summary>POST one move. The caller reads the status and body.</summary>
    internal static async Task<HttpResponseMessage> MoveAsync(SplitHost host, string id, string direction, string? requestId = null)
    {
        var json = "{\"type\":\"move\",\"direction\":\"" + direction + "\"}";
        return await PostActionAsync(host, id, json, requestId);
    }

    /// <summary>POST /api/sessions/{id}/actions with any body text (also a malformed one).</summary>
    internal static async Task<HttpResponseMessage> PostActionAsync(SplitHost host, string id, string bodyText, string? requestId = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{sessionsUrl}/{id}/actions") { Content = Json(bodyText) };
        if (requestId is not null)
        {
            request.Headers.Add(requestIdHeader, requestId);
        }

        return await host.Game.SendAsync(request);
    }

    /// <summary>Plays the moves in order; every one must be accepted (200).</summary>
    internal static async Task PlayAcceptedMovesAsync(SplitHost host, string id, IEnumerable<string> directions)
    {
        foreach (var direction in directions)
        {
            using var response = await MoveAsync(host, id, direction);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
    }

    /// <summary>The independent GET: the stored session as game-api reads it back.</summary>
    internal static async Task<JsonNode> GetSessionAsync(SplitHost host, string id)
    {
        using var response = await host.Game.GetAsync($"{sessionsUrl}/{id}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadJsonAsync(response);
    }
}
