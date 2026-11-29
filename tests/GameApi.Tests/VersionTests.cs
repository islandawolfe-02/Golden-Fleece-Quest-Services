using System.Net;
using System.Text.Json.Nodes;
using Xunit;

namespace Academy.Api.Tests;

/// <summary>
/// Step 9 (ADR-0007, M3): every session has a version. Reads and accepted moves return it as an ETag, and a move may
/// carry If-Match. A wrong version is 412 STALE_VERSION and writes nothing. Expected values are written by hand:
/// a new session is version 0, each accepted move adds exactly 1, a rejected move adds nothing.
/// </summary>
public class VersionTests
{
    private const string quotedZero = "\"0\"";
    private const string quotedOne = "\"1\"";
    private const string quotedTwo = "\"2\"";

    // East from the start of the reference board is free (it ends at (1,0)); south from there is the wall (1,1).
    private const string east = "east";
    private const string south = "south";

    private static async Task<HttpResponseMessage> MoveAsync(SplitHost host, string id, string direction, string? ifMatch, string requestId = "req-version")
    {
        var json = "{\"type\":\"move\",\"direction\":\"" + direction + "\"}";
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/sessions/{id}/actions") { Content = GameCalls.Json(json) };
        request.Headers.Add("X-Request-Id", requestId);
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return await host.Game.SendAsync(request);
    }

    // The independent GET, returning the ETag header and the body together.
    private static async Task<(string? ETag, JsonNode Body)> GetAsync(SplitHost host, string id)
    {
        using var response = await host.Game.GetAsync($"/api/sessions/{id}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var tag = response.Headers.ETag?.ToString();
        return (tag, await GameCalls.ReadJsonAsync(response));
    }

    [Fact]
    public async Task Accepted_move_adds_one_to_the_version_and_returns_the_etag()
    {
        // Arrange: a new reference session is version 0.
        await using var host = await SplitHost.StartAsync();
        var id = await GameCalls.CreateSessionAsync(host, GameCalls.ReferenceBoardId);
        var first = await GetAsync(host, id);

        // Act: one accepted move that names the version it was based on.
        using var response = await MoveAsync(host, id, east, ifMatch: quotedZero);
        var later = await GetAsync(host, id);

        // Assert: the move answers 200 with ETag "1", and the independent GET agrees.
        Assert.Equal(quotedZero, first.ETag);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(quotedOne, response.Headers.ETag?.ToString());
        Assert.Equal(quotedOne, later.ETag);
    }

    [Fact]
    public async Task Stale_If_Match_returns_412_STALE_VERSION_and_GET_is_unchanged()
    {
        // Arrange: a new session is version 0, so version 5 is stale.
        await using var host = await SplitHost.StartAsync();
        var id = await GameCalls.CreateSessionAsync(host, GameCalls.ReferenceBoardId);
        var before = await GetAsync(host, id);

        // Act
        using var response = await MoveAsync(host, id, east, ifMatch: "\"5\"", requestId: "req-stale");
        var body = await GameCalls.ReadJsonAsync(response);
        var after = await GetAsync(host, id);

        // Assert: 412 with the code and the request id, and nothing changed (body and ETag).
        Assert.Equal(HttpStatusCode.PreconditionFailed, response.StatusCode);
        Assert.Equal("STALE_VERSION", body["code"]!.GetValue<string>());
        Assert.Equal("req-stale", body["requestId"]!.GetValue<string>());
        Assert.True(JsonNode.DeepEquals(before.Body, after.Body));
        Assert.Equal(quotedZero, after.ETag);
    }

    [Fact]
    public async Task Same_If_Match_sent_twice_gives_one_move_and_one_412()
    {
        // Arrange
        await using var host = await SplitHost.StartAsync();
        var id = await GameCalls.CreateSessionAsync(host, GameCalls.ReferenceBoardId);

        // Act: the second request is the first one sent again (a double click with the same version).
        using var first = await MoveAsync(host, id, east, ifMatch: quotedZero);
        using var second = await MoveAsync(host, id, east, ifMatch: quotedZero);
        var after = await GetAsync(host, id);

        // Assert: only one east move happened: (1,0), 5 of 6 moves left, version 1.
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, second.StatusCode);
        Assert.Equal(1, after.Body["state"]!["position"]!["x"]!.GetValue<int>());
        Assert.Equal(5, after.Body["state"]!["movesRemaining"]!.GetValue<int>());
        Assert.Equal(quotedOne, after.ETag);
    }

    [Fact]
    public async Task Missing_If_Match_keeps_the_supplied_behaviour()
    {
        // Arrange
        await using var host = await SplitHost.StartAsync();
        var id = await GameCalls.CreateSessionAsync(host, GameCalls.ReferenceBoardId);

        // Act: two moves with no If-Match at all, as the supplied browser checker sends them.
        using var first = await MoveAsync(host, id, east, ifMatch: null);
        using var second = await MoveAsync(host, id, east, ifMatch: null);
        var after = await GetAsync(host, id);

        // Assert: east to (1,0) is fine, east again to (2,0) takes the treasure; both accepted, version 2.
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(quotedTwo, after.ETag);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("\"abc\"")]
    [InlineData("\"-1\"")]
    [InlineData("\"\"")]
    [InlineData("W/\"0\"")]
    [InlineData("\"0\", \"1\"")]
    [InlineData("\"99999999999999999999\"")]
    public async Task Malformed_If_Match_returns_400_INVALID_REQUEST_and_GET_is_unchanged(string ifMatch)
    {
        // Arrange
        await using var host = await SplitHost.StartAsync();
        var id = await GameCalls.CreateSessionAsync(host, GameCalls.ReferenceBoardId);
        var before = await GetAsync(host, id);

        // Act
        using var response = await MoveAsync(host, id, east, ifMatch, requestId: "req-bad-if-match");
        var body = await GameCalls.ReadJsonAsync(response);
        var after = await GetAsync(host, id);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("INVALID_REQUEST", body["code"]!.GetValue<string>());
        Assert.Equal("req-bad-if-match", body["requestId"]!.GetValue<string>());
        Assert.True(JsonNode.DeepEquals(before.Body, after.Body));
        Assert.Equal(quotedZero, after.ETag);
    }

    [Fact]
    public async Task Star_If_Match_skips_the_check()
    {
        // Arrange: the session is at version 1 after one move.
        await using var host = await SplitHost.StartAsync();
        var id = await GameCalls.CreateSessionAsync(host, GameCalls.ReferenceBoardId);
        using var firstMove = await MoveAsync(host, id, east, ifMatch: quotedZero);
        Assert.Equal(HttpStatusCode.OK, firstMove.StatusCode);

        // Act: "*" means "whatever the version is".
        using var response = await MoveAsync(host, id, east, ifMatch: "*");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(quotedTwo, response.Headers.ETag?.ToString());
    }

    [Fact]
    public async Task Rejected_move_does_not_change_the_version()
    {
        // Arrange: one accepted move puts the player at (1,0), directly above the wall (1,1).
        await using var host = await SplitHost.StartAsync();
        var id = await GameCalls.CreateSessionAsync(host, GameCalls.ReferenceBoardId);
        using var firstMove = await MoveAsync(host, id, east, ifMatch: quotedZero);
        Assert.Equal(HttpStatusCode.OK, firstMove.StatusCode);
        var before = await GetAsync(host, id);

        // Act: south into the wall, with the right version.
        using var response = await MoveAsync(host, id, south, ifMatch: quotedOne);
        var after = await GetAsync(host, id);

        // Assert: rejected by the rules (409), nothing written, version still 1.
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.True(JsonNode.DeepEquals(before.Body, after.Body));
        Assert.Equal(quotedOne, after.ETag);
    }
}
