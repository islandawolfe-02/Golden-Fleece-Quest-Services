using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace Academy.Api.Tests;

/// <summary>
/// Step 10 (ADR-0007): the Idempotency-Key on a move. The same key and the same request replays the ORIGINAL answer
/// (with the first ETag and the Idempotent-Replayed header) and moves nothing; the same key for another request or
/// another session is 422 IDEMPOTENCY_KEY_REUSED; a rejected request stores no key. The replay is looked up before
/// If-Match and the rules, so a replay of an accepted move stays 200 even though the version moved on, and a replay
/// of a winning move is not GAME_COMPLETE. Expected values are written by hand (the reference board).
/// </summary>
public class IdempotencyTests
{
    private const string replayedHeader = "Idempotent-Replayed";
    private const string east = "east";
    private const string south = "south";

    private static async Task<HttpResponseMessage> MoveAsync(SplitHost host, string id, string direction, string? key, string? ifMatch = null, string requestId = "req-idem")
    {
        var json = "{\"type\":\"move\",\"direction\":\"" + direction + "\"}";
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/sessions/{id}/actions") { Content = GameCalls.Json(json) };
        request.Headers.Add("X-Request-Id", requestId);
        if (key is not null)
        {
            request.Headers.TryAddWithoutValidation("Idempotency-Key", key);
        }

        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return await host.Game.SendAsync(request);
    }

    private static bool IsReplay(HttpResponseMessage response)
    {
        return response.Headers.TryGetValues(replayedHeader, out var values) && values.Single() == "true";
    }

    private static async Task<(string? ETag, JsonNode Body)> GetAsync(SplitHost host, string id)
    {
        using var response = await host.Game.GetAsync($"/api/sessions/{id}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (response.Headers.ETag?.ToString(), await GameCalls.ReadJsonAsync(response));
    }

    private static async Task<HttpStatusCode> StoredKeyStatusAsync(SplitHost host, string key)
    {
        using var response = await host.Store.GetAsync($"/internal/idempotency/{key}");
        return response.StatusCode;
    }

    [Fact]
    public async Task Double_click_with_the_same_key_gives_one_move_and_a_byte_identical_response()
    {
        // Arrange
        await using var host = await SplitHost.StartAsync();
        var id = await GameCalls.CreateSessionAsync(host, GameCalls.ReferenceBoardId);

        // Act: the same click sent twice.
        using var first = await MoveAsync(host, id, east, key: "click-1");
        using var second = await MoveAsync(host, id, east, key: "click-1");
        var firstText = await first.Content.ReadAsStringAsync();
        var secondText = await second.Content.ReadAsStringAsync();
        var after = await GetAsync(host, id);

        // Assert: both 200 with the same bytes; only the second is marked as a replay; one east move: (1,0), 5 of 6 left, version 1.
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(firstText, secondText);
        Assert.False(IsReplay(first));
        Assert.True(IsReplay(second));
        Assert.Equal(1, after.Body["state"]!["position"]!["x"]!.GetValue<int>());
        Assert.Equal(5, after.Body["state"]!["movesRemaining"]!.GetValue<int>());
        Assert.Equal("\"1\"", after.ETag);
    }

    [Fact]
    public async Task Replay_carries_Idempotent_Replayed_header_and_the_first_etag()
    {
        // Arrange: key one moves to version 1, a second key moves on to version 2.
        await using var host = await SplitHost.StartAsync();
        var id = await GameCalls.CreateSessionAsync(host, GameCalls.ReferenceBoardId);
        using var first = await MoveAsync(host, id, east, key: "click-a");
        using var later = await MoveAsync(host, id, east, key: "click-b");
        Assert.Equal("\"1\"", first.Headers.ETag?.ToString());
        Assert.Equal("\"2\"", later.Headers.ETag?.ToString());

        // Act: the first click is sent again.
        using var replay = await MoveAsync(host, id, east, key: "click-a");
        var after = await GetAsync(host, id);

        // Assert: the replay says so and carries the ETag of the original answer, not the current version.
        Assert.True(IsReplay(replay));
        Assert.Equal("\"1\"", replay.Headers.ETag?.ToString());
        Assert.Equal("\"2\"", after.ETag);
    }

    [Fact]
    public async Task Same_key_with_another_direction_returns_422_IDEMPOTENCY_KEY_REUSED_and_GET_is_unchanged()
    {
        // Arrange
        await using var host = await SplitHost.StartAsync();
        var id = await GameCalls.CreateSessionAsync(host, GameCalls.ReferenceBoardId);
        using var first = await MoveAsync(host, id, east, key: "click-2");
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var before = await GetAsync(host, id);

        // Act: the same key for a different request.
        using var second = await MoveAsync(host, id, south, key: "click-2", requestId: "req-reused");
        var body = await GameCalls.ReadJsonAsync(second);
        var after = await GetAsync(host, id);

        // Assert
        Assert.Equal(HttpStatusCode.UnprocessableEntity, second.StatusCode);
        Assert.Equal("IDEMPOTENCY_KEY_REUSED", body["code"]!.GetValue<string>());
        Assert.Equal("req-reused", body["requestId"]!.GetValue<string>());
        Assert.True(JsonNode.DeepEquals(before.Body, after.Body));
        Assert.Equal("\"1\"", after.ETag);
    }

    [Fact]
    public async Task Same_key_on_another_session_returns_422()
    {
        // Arrange
        await using var host = await SplitHost.StartAsync();
        var idA = await GameCalls.CreateSessionAsync(host, GameCalls.ReferenceBoardId);
        var idB = await GameCalls.CreateSessionAsync(host, GameCalls.ReferenceBoardId);
        using var first = await MoveAsync(host, idA, east, key: "click-3");
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var before = await GetAsync(host, idB);

        // Act
        using var second = await MoveAsync(host, idB, east, key: "click-3");
        var body = await GameCalls.ReadJsonAsync(second);
        var after = await GetAsync(host, idB);

        // Assert
        Assert.Equal(HttpStatusCode.UnprocessableEntity, second.StatusCode);
        Assert.Equal("IDEMPOTENCY_KEY_REUSED", body["code"]!.GetValue<string>());
        Assert.True(JsonNode.DeepEquals(before.Body, after.Body));
        Assert.Equal("\"0\"", after.ETag);
    }

    [Fact]
    public async Task Replay_of_a_winning_move_is_a_replay_not_GAME_COMPLETE()
    {
        // Arrange: East, East, South, then the winning South with a key (score 10).
        await using var host = await SplitHost.StartAsync();
        var id = await GameCalls.CreateSessionAsync(host, GameCalls.ReferenceBoardId);
        await GameCalls.PlayAcceptedMovesAsync(host, id, [east, east, south]);
        using var winning = await MoveAsync(host, id, south, key: "win-1");
        Assert.Equal(HttpStatusCode.OK, winning.StatusCode);

        // Act: the winning click is sent again, and a different move without a key is sent too.
        using var replay = await MoveAsync(host, id, south, key: "win-1");
        using var unkeyed = await MoveAsync(host, id, south, key: null);
        var replayBody = await GameCalls.ReadJsonAsync(replay);
        var unkeyedBody = await GameCalls.ReadJsonAsync(unkeyed);

        // Assert: the replay is the original 200 (won, score 10); the same move without the key is GAME_COMPLETE.
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.True(IsReplay(replay));
        Assert.Equal("won", replayBody["state"]!["status"]!.GetValue<string>());
        Assert.Equal(10, replayBody["state"]!["score"]!.GetValue<int>());
        Assert.Equal(HttpStatusCode.Conflict, unkeyed.StatusCode);
        Assert.Equal("GAME_COMPLETE", unkeyedBody["code"]!.GetValue<string>());
    }

    [Fact]
    public async Task Rejected_move_stores_no_key()
    {
        // Arrange: East to (1,0); South from there is the wall (1,1).
        await using var host = await SplitHost.StartAsync();
        var id = await GameCalls.CreateSessionAsync(host, GameCalls.ReferenceBoardId);
        await GameCalls.PlayAcceptedMovesAsync(host, id, [east]);

        // Act: the wall move carries a key and is rejected; then the same key is used for a legal move.
        using var rejected = await MoveAsync(host, id, south, key: "click-wall");
        var keyAfterReject = await StoredKeyStatusAsync(host, "click-wall");
        using var legal = await MoveAsync(host, id, "west", key: "click-wall");

        // Assert: 409, no key stored, so the key is still free: the legal move is accepted and is not a replay.
        Assert.Equal(HttpStatusCode.Conflict, rejected.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, keyAfterReject);
        Assert.Equal(HttpStatusCode.OK, legal.StatusCode);
        Assert.False(IsReplay(legal));
    }

    [Theory]
    [InlineData("bad key")]
    [InlineData("a,b")]
    [InlineData("key!")]
    // An empty value is not tested here: the in-memory test client does not send an empty header (the pure rule IdempotencyRules.IsValidKey("") is tested).
    public async Task Key_with_unsafe_characters_returns_400_and_GET_is_unchanged(string key)
    {
        // Arrange
        await using var host = await SplitHost.StartAsync();
        var id = await GameCalls.CreateSessionAsync(host, GameCalls.ReferenceBoardId);
        var before = await GetAsync(host, id);

        // Act
        using var response = await MoveAsync(host, id, east, key);
        var body = await GameCalls.ReadJsonAsync(response);
        var after = await GetAsync(host, id);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("INVALID_REQUEST", body["code"]!.GetValue<string>());
        Assert.True(JsonNode.DeepEquals(before.Body, after.Body));
        Assert.Equal("\"0\"", after.ETag);
    }

    [Fact]
    public async Task Key_of_65_characters_returns_400()
    {
        // Arrange
        await using var host = await SplitHost.StartAsync();
        var id = await GameCalls.CreateSessionAsync(host, GameCalls.ReferenceBoardId);

        // Act
        using var response = await MoveAsync(host, id, east, new string('k', 65));

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Replay_of_an_accepted_move_returns_the_original_200_even_though_the_version_moved_on()
    {
        // Arrange: key "click-if" moved the session from version 0 to 1 with If-Match "0"; a later move made it version 2.
        await using var host = await SplitHost.StartAsync();
        var id = await GameCalls.CreateSessionAsync(host, GameCalls.ReferenceBoardId);
        using var first = await MoveAsync(host, id, east, key: "click-if", ifMatch: "\"0\"");
        using var later = await MoveAsync(host, id, east, key: "click-later", ifMatch: "\"1\"");
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, later.StatusCode);

        // Act: the first request is sent again with its old If-Match "0", which is now stale.
        using var replay = await MoveAsync(host, id, east, key: "click-if", ifMatch: "\"0\"");
        var after = await GetAsync(host, id);

        // Assert: still the original 200 (not 412), the same bytes, the first ETag; nothing moved.
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.True(IsReplay(replay));
        Assert.Equal(await first.Content.ReadAsStringAsync(), await replay.Content.ReadAsStringAsync());
        Assert.Equal("\"1\"", replay.Headers.ETag?.ToString());
        Assert.Equal("\"2\"", after.ETag);
    }

    [Fact]
    public async Task Stale_412_stores_no_key_so_the_same_request_gets_412_again_and_a_corrected_one_is_accepted()
    {
        // Arrange: a new session is version 0, so If-Match "5" is stale.
        await using var host = await SplitHost.StartAsync();
        var id = await GameCalls.CreateSessionAsync(host, GameCalls.ReferenceBoardId);

        // Act: the stale request is sent twice, then the same key with the right version.
        using var first = await MoveAsync(host, id, east, key: "click-412", ifMatch: "\"5\"");
        using var second = await MoveAsync(host, id, east, key: "click-412", ifMatch: "\"5\"");
        var keyAfter = await StoredKeyStatusAsync(host, "click-412");
        using var corrected = await MoveAsync(host, id, east, key: "click-412", ifMatch: "\"0\"");

        // Assert: the original 412 again each time (it is not a replay, because a rejection writes nothing, not even a key);
        // the key is free, so the corrected request is a new, accepted move.
        Assert.Equal(HttpStatusCode.PreconditionFailed, first.StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, second.StatusCode);
        Assert.False(IsReplay(second));
        Assert.Equal(HttpStatusCode.NotFound, keyAfter);
        Assert.Equal(HttpStatusCode.OK, corrected.StatusCode);
        Assert.False(IsReplay(corrected));
        Assert.Equal("\"1\"", corrected.Headers.ETag?.ToString());
    }

    [Fact]
    public async Task Two_simultaneous_identical_keyed_moves_apply_once_and_the_other_is_a_replay()
    {
        // Arrange: a new reference session, and one move (east) that two requests send at the same moment with one key.
        await using var host = await SplitHost.StartAsync();
        var id = await GameCalls.CreateSessionAsync(host, GameCalls.ReferenceBoardId);

        // Act: both are started before either is awaited, so they race for the store's write lock.
        var firstTask = MoveAsync(host, id, east, key: "click-race", requestId: "req-race-1");
        var secondTask = MoveAsync(host, id, east, key: "click-race", requestId: "req-race-2");
        using var first = await firstTask;
        using var second = await secondTask;
        var after = await GetAsync(host, id);

        // Assert: both answers are 200, exactly one is a replay, they carry the same text, and an independent GET shows one
        // move (x=1, 5 moves left, version 1), not two.
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(1, new[] { IsReplay(first), IsReplay(second) }.Count(isReplay => isReplay));
        Assert.Equal(await first.Content.ReadAsStringAsync(), await second.Content.ReadAsStringAsync());
        Assert.Equal(1, after.Body["state"]!["position"]!["x"]!.GetValue<int>());
        Assert.Equal(5, after.Body["state"]!["movesRemaining"]!.GetValue<int>());
        Assert.Equal("\"1\"", after.ETag);
    }

    [Fact]
    public async Task Same_key_with_a_different_If_Match_is_still_the_same_request_and_replays()
    {
        // Arrange: the fingerprint is the move only (type and direction); If-Match is deliberately NOT part of it, because it
        // says which version the client saw, not what the client asked for (see IdempotencyRules.CanonicalBody).
        await using var host = await SplitHost.StartAsync();
        var id = await GameCalls.CreateSessionAsync(host, GameCalls.ReferenceBoardId);
        using var first = await MoveAsync(host, id, east, key: "click-etag", ifMatch: "\"0\"");

        // Act: the same key and move, with another If-Match.
        using var second = await MoveAsync(host, id, east, key: "click-etag", ifMatch: "\"9\"");

        // Assert: a replay of the original answer, not 422 and not 412.
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.True(IsReplay(second));
        Assert.Equal(await first.Content.ReadAsStringAsync(), await second.Content.ReadAsStringAsync());
    }
}
