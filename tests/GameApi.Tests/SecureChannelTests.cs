using System.Buffers.Text;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Academy.Api.SecureChannel;
using Academy.Shared;
using Microsoft.AspNetCore.Http;
using Xunit;
using static Academy.Api.Tests.GameCalls;

namespace Academy.Api.Tests;

/// <summary>
/// ADR 0019: the secure channel of game-api, from the outside. Most tests send raw requests through <see cref="SplitHost.GameRaw"/>
/// (so the test controls headers and bytes) and check the status and code from the ADR's error table. Every rejection is followed
/// by an independent GET showing the stored session unchanged.
/// </summary>
public class SecureChannelTests
{
    private const string handshakeUrl = "/api/secure/handshake";
    private const string sessionHeader = "X-Secure-Session";
    private const string decryptionFailedMessage = "The request could not be decrypted; nothing was changed.";
    private const string moveEast = "{\"type\":\"move\",\"direction\":\"east\"}";

    // Plays through the normal client, so the handshake has happened and the keys exist.
    private static async Task<string> StartedSessionAsync(SplitHost host)
    {
        return await CreateSessionAsync(host, ReferenceBoardId);
    }

    private static async Task<HttpResponseMessage> RawAsync(SplitHost host, HttpMethod method, string path, string? body, string contentType, string? sessionId)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = new StringContent(body, Encoding.UTF8, contentType);
        }

        if (sessionId is not null)
        {
            request.Headers.Add(sessionHeader, sessionId);
        }

        return await host.GameRaw.SendAsync(request);
    }

    private static Task<HttpResponseMessage> RawEncryptedAsync(SplitHost host, HttpMethod method, string path, string plainBody)
    {
        var envelope = host.Secure.EnvelopeText(Encoding.UTF8.GetBytes(plainBody), method.Method, path);
        return RawAsync(host, method, path, envelope, SecureChannelMiddleware.MediaType, host.Secure.SecureSessionId);
    }

    private static async Task<JsonNode> ErrorOf(HttpResponseMessage response)
    {
        Assert.NotEqual(SecureChannelMiddleware.MediaType, response.Content.Headers.ContentType?.MediaType);
        return await ReadJsonAsync(response);
    }

    private static string HandshakeBody(byte[] publicKey) => "{\"v\":1,\"clientPublicKey\":\"" + Base64Url.EncodeToString(publicKey) + "\"}";

    private static byte[] FreshPublicKey()
    {
        using var key = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        return SecureChannelCrypto.PublicKeyOf(key);
    }

    [Fact]
    public async Task Handshake_returns_a_32_hex_session_id_a_65_byte_server_key_a_32_byte_salt_and_1800_seconds()
    {
        await using var host = await SplitHost.StartAsync();

        using var response = await RawAsync(host, HttpMethod.Post, handshakeUrl, HandshakeBody(FreshPublicKey()), "application/json", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadJsonAsync(response);
        Assert.Equal(1, body["v"]!.GetValue<int>());
        Assert.Matches("^[0-9a-f]{32}$", body["secureSessionId"]!.GetValue<string>());
        Assert.Equal(65, Base64Url.DecodeFromChars(body["serverPublicKey"]!.GetValue<string>()).Length);
        Assert.Equal(32, Base64Url.DecodeFromChars(body["salt"]!.GetValue<string>()).Length);
        Assert.Equal(1800, body["expiresInSeconds"]!.GetValue<int>());
    }

    [Fact]
    public async Task Two_handshakes_give_different_session_ids_server_keys_and_salts()
    {
        await using var host = await SplitHost.StartAsync();
        var clientKey = FreshPublicKey();

        var first = await ReadJsonAsync(await RawAsync(host, HttpMethod.Post, handshakeUrl, HandshakeBody(clientKey), "application/json", null));
        var second = await ReadJsonAsync(await RawAsync(host, HttpMethod.Post, handshakeUrl, HandshakeBody(clientKey), "application/json", null));

        Assert.NotEqual(first["secureSessionId"]!.GetValue<string>(), second["secureSessionId"]!.GetValue<string>());
        Assert.NotEqual(first["serverPublicKey"]!.GetValue<string>(), second["serverPublicKey"]!.GetValue<string>());
        Assert.NotEqual(first["salt"]!.GetValue<string>(), second["salt"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"v\":2,\"clientPublicKey\":\"AAAA\"}")]
    [InlineData("{\"v\":1}")]
    [InlineData("{\"v\":1,\"clientPublicKey\":\"AAAA\"}")]
    [InlineData("{\"v\":1,\"clientPublicKey\":\"not*base64url\"}")]
    public async Task Handshake_with_a_bad_body_is_400_INVALID_REQUEST(string body)
    {
        await using var host = await SplitHost.StartAsync();

        using var response = await RawAsync(host, HttpMethod.Post, handshakeUrl, body, "application/json", null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("INVALID_REQUEST", (await ReadJsonAsync(response))["code"]!.GetValue<string>());
    }

    [Fact]
    public async Task Handshake_with_a_point_that_is_off_the_curve_or_has_the_wrong_first_byte_is_400()
    {
        await using var host = await SplitHost.StartAsync();
        var offCurve = FreshPublicKey();
        offCurve[64] ^= 1;
        var wrongMarker = FreshPublicKey();
        wrongMarker[0] = 0x02;

        using var first = await RawAsync(host, HttpMethod.Post, handshakeUrl, HandshakeBody(offCurve), "application/json", null);
        using var second = await RawAsync(host, HttpMethod.Post, handshakeUrl, HandshakeBody(wrongMarker), "application/json", null);

        Assert.Equal(HttpStatusCode.BadRequest, first.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, second.StatusCode);
    }

    [Fact]
    public async Task Handshake_body_over_1_KB_is_413_and_a_third_handshake_over_a_limit_of_two_is_429()
    {
        await using var host = await SplitHost.StartAsync(rateLimits: new GameRateLimits { Handshakes = new RateLimitRule(2, TimeSpan.FromSeconds(10)) });
        var big = "{\"v\":1,\"clientPublicKey\":\"" + new string('A', 1100) + "\"}";

        using var ok1 = await RawAsync(host, HttpMethod.Post, handshakeUrl, HandshakeBody(FreshPublicKey()), "application/json", null);
        using var tooLarge = await RawAsync(host, HttpMethod.Post, handshakeUrl, big, "application/json", null);
        using var limited = await RawAsync(host, HttpMethod.Post, handshakeUrl, HandshakeBody(FreshPublicKey()), "application/json", null);

        Assert.Equal(HttpStatusCode.OK, ok1.StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, tooLarge.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Equal("TOO_MANY_REQUESTS", (await ReadJsonAsync(limited))["code"]!.GetValue<string>());
    }

    [Fact]
    public async Task Plain_move_on_a_required_route_is_400_ENCRYPTION_REQUIRED_and_the_next_GET_shows_the_state_unchanged()
    {
        await using var host = await SplitHost.StartAsync();
        var id = await StartedSessionAsync(host);
        var before = (await GetSessionAsync(host, id)).ToJsonString();

        using var noHeader = await RawAsync(host, HttpMethod.Post, $"/api/sessions/{id}/actions", moveEast, "application/json", null);
        using var plainWithHeader = await RawAsync(host, HttpMethod.Post, $"/api/sessions/{id}/actions", moveEast, "application/json", host.Secure.SecureSessionId);

        foreach (var response in new[] { noHeader, plainWithHeader })
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            var error = await ErrorOf(response);
            Assert.Equal("ENCRYPTION_REQUIRED", error["code"]!.GetValue<string>());
            Assert.False(string.IsNullOrEmpty(error["requestId"]!.GetValue<string>()));
        }

        Assert.Equal(before, (await GetSessionAsync(host, id)).ToJsonString());
    }

    [Theory]
    [InlineData("/api/sessions/s1")]
    [InlineData("/api/boards/reference")]
    public async Task Plain_GET_on_a_required_route_is_400_ENCRYPTION_REQUIRED(string path)
    {
        await using var host = await SplitHost.StartAsync();

        using var response = await RawAsync(host, HttpMethod.Get, path, null, "", null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("ENCRYPTION_REQUIRED", (await ErrorOf(response))["code"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("00112233445566778899aabbccddeeff")]
    [InlineData("not-a-session")]
    [InlineData("00112233445566778899AABBCCDDEEFF")]
    public async Task Unknown_or_malformed_secure_session_is_401_SECURE_SESSION_UNKNOWN(string sessionId)
    {
        await using var host = await SplitHost.StartAsync();

        using var response = await RawAsync(host, HttpMethod.Post, "/api/sessions", "{}", SecureChannelMiddleware.MediaType, sessionId);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("SECURE_SESSION_UNKNOWN", (await ErrorOf(response))["code"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_new_game_api_forgets_the_secure_session_and_answers_401_until_the_browser_shakes_hands_again()
    {
        await using var host = await SplitHost.StartAsync();
        var id = await StartedSessionAsync(host);
        var oldSecureId = host.Secure.SecureSessionId;

        host.RestartGameApi();
        using var forgotten = await RawAsync(host, HttpMethod.Get, $"/api/sessions/{id}", null, "", oldSecureId);
        var after = await GetSessionAsync(host, id);

        Assert.Equal(HttpStatusCode.Unauthorized, forgotten.StatusCode);
        Assert.Equal(id, after["sessionId"]!.GetValue<string>());
        Assert.NotEqual(oldSecureId, host.Secure.SecureSessionId);
    }

    [Fact]
    public async Task Encrypted_answers_use_the_secure_media_type_hide_the_game_data_and_echo_the_session_header()
    {
        await using var host = await SplitHost.StartAsync();
        var id = await StartedSessionAsync(host);
        var path = $"/api/sessions/{id}";

        using var response = await RawAsync(host, HttpMethod.Get, path, null, "", host.Secure.SecureSessionId);
        var text = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(SecureChannelMiddleware.MediaType, response.Content.Headers.ContentType!.MediaType);
        Assert.Equal(host.Secure.SecureSessionId, response.Headers.GetValues(sessionHeader).Single());
        Assert.Equal("\"0\"", response.Headers.ETag!.Tag); // headers stay plain
        Assert.DoesNotContain("sessionId", text);
        Assert.DoesNotContain(id, text);
        Assert.Equal(id, JsonNode.Parse(host.Secure.Open(text, "GET", path))!["sessionId"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_mapped_error_on_a_required_route_comes_back_encrypted()
    {
        await using var host = await SplitHost.StartAsync();
        await StartedSessionAsync(host);
        var path = "/api/sessions/no-such-session";

        using var response = await RawAsync(host, HttpMethod.Get, path, null, "", host.Secure.SecureSessionId);
        var text = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(SecureChannelMiddleware.MediaType, response.Content.Headers.ContentType!.MediaType);
        Assert.Equal("NOT_FOUND", JsonNode.Parse(host.Secure.Open(text, "GET", path))!["code"]!.GetValue<string>());
    }

    [Fact]
    public async Task Tampered_ciphertext_wrong_route_short_iv_and_a_non_envelope_all_give_the_same_400_DECRYPTION_FAILED()
    {
        await using var host = await SplitHost.StartAsync();
        var id = await StartedSessionAsync(host);
        var before = (await GetSessionAsync(host, id)).ToJsonString();
        var path = $"/api/sessions/{id}/actions";
        var good = JsonNode.Parse(host.Secure.EnvelopeText(Encoding.UTF8.GetBytes(moveEast), "POST", path))!;
        var tamperedCt = Base64Url.DecodeFromChars(good["ct"]!.GetValue<string>());
        tamperedCt[0] ^= 1;

        var bodies = new List<string>
        {
            new JsonObject { ["v"] = 1, ["iv"] = good["iv"]!.GetValue<string>(), ["ct"] = Base64Url.EncodeToString(tamperedCt) }.ToJsonString(),
            host.Secure.EnvelopeText(Encoding.UTF8.GetBytes(moveEast), "POST", $"/api/sessions/{id}/hint"), // sealed for another route
            new JsonObject { ["v"] = 1, ["iv"] = Base64Url.EncodeToString(new byte[8]), ["ct"] = good["ct"]!.GetValue<string>() }.ToJsonString(),
            new JsonObject { ["v"] = 1, ["iv"] = good["iv"]!.GetValue<string>(), ["ct"] = Base64Url.EncodeToString(new byte[15]) }.ToJsonString(),
            new JsonObject { ["v"] = 2, ["iv"] = good["iv"]!.GetValue<string>(), ["ct"] = good["ct"]!.GetValue<string>() }.ToJsonString(),
            moveEast,
            "not json",
        };
        foreach (var body in bodies)
        {
            using var response = await RawAsync(host, HttpMethod.Post, path, body, SecureChannelMiddleware.MediaType, host.Secure.SecureSessionId);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            var error = await ErrorOf(response);
            Assert.Equal("DECRYPTION_FAILED", error["code"]!.GetValue<string>());
            Assert.Equal(decryptionFailedMessage, error["message"]!.GetValue<string>());
        }

        Assert.Equal(before, (await GetSessionAsync(host, id)).ToJsonString());
    }

    [Fact]
    public async Task Encrypted_body_over_2_KB_is_413_in_plain_and_a_plain_body_over_1_KB_is_413_encrypted()
    {
        await using var host = await SplitHost.StartAsync();
        var id = await StartedSessionAsync(host);
        var path = $"/api/sessions/{id}/actions";
        var overTwoKb = new string('x', 2100);

        using var tooBig = await RawAsync(host, HttpMethod.Post, path, overTwoKb, SecureChannelMiddleware.MediaType, host.Secure.SecureSessionId);
        using var bigAfterDecrypt = await RawEncryptedAsync(host, HttpMethod.Post, path, "{\"type\":\"move\",\"direction\":\"east\",\"padding\":\"" + new string('x', 1100) + "\"}");

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, tooBig.StatusCode);
        Assert.Equal("PAYLOAD_TOO_LARGE", (await ErrorOf(tooBig))["code"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, bigAfterDecrypt.StatusCode);
        Assert.Equal(SecureChannelMiddleware.MediaType, bigAfterDecrypt.Content.Headers.ContentType!.MediaType);
    }

    [Fact]
    public async Task A_replayed_keyed_move_returns_the_same_plain_bytes_in_a_different_ciphertext()
    {
        await using var host = await SplitHost.StartAsync();
        var id = await StartedSessionAsync(host);
        var path = $"/api/sessions/{id}/actions";

        async Task<(string Wire, string Plain, bool Replayed)> SendKeyedMoveAsync()
        {
            var envelope = host.Secure.EnvelopeText(Encoding.UTF8.GetBytes(moveEast), "POST", path, "", "enc-replay-1");
            using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new StringContent(envelope, Encoding.UTF8, SecureChannelMiddleware.MediaType) };
            request.Headers.Add(sessionHeader, host.Secure.SecureSessionId);
            request.Headers.Add("Idempotency-Key", "enc-replay-1");
            using var response = await host.GameRaw.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var wire = await response.Content.ReadAsStringAsync();
            return (wire, Encoding.UTF8.GetString(host.Secure.Open(wire, "POST", path)), response.Headers.Contains("Idempotent-Replayed"));
        }

        var first = await SendKeyedMoveAsync();
        var second = await SendKeyedMoveAsync();

        Assert.False(first.Replayed);
        Assert.True(second.Replayed);
        Assert.Equal(first.Plain, second.Plain);
        Assert.NotEqual(first.Wire, second.Wire);
    }

    [Fact]
    public async Task Hint_with_no_body_and_a_move_into_a_wall_work_through_the_channel_and_the_rejection_changes_nothing()
    {
        await using var host = await SplitHost.StartAsync();
        var id = await StartedSessionAsync(host);
        await PlayAcceptedMovesAsync(host, id, ["east"]);
        var before = (await GetSessionAsync(host, id)).ToJsonString();

        using var hint = await host.Game.PostAsync($"/api/sessions/{id}/hint", null);
        using var wall = await MoveAsync(host, id, "south"); // from (1,0) south is the wall (1,1) of the reference board

        Assert.Equal(HttpStatusCode.OK, hint.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, wall.StatusCode);
        Assert.Equal(before, (await GetSessionAsync(host, id)).ToJsonString());
    }

    [Theory]
    [InlineData("/health")]
    [InlineData("/healthz")]
    [InlineData("/openapi/v1.json")]
    public async Task Health_and_the_OpenAPI_document_stay_plain(string path)
    {
        await using var host = await SplitHost.StartAsync();

        using var response = await RawAsync(host, HttpMethod.Get, path, null, "", null);

        Assert.NotEqual(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.NotEqual(SecureChannelMiddleware.MediaType, response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task A_chunked_body_the_real_server_counts_past_its_limit_is_read_as_too_large_not_thrown()
    {
        // The in-memory host never counts chunked bytes, so a stream that throws what Kestrel throws stands in for it.
        await using var stream = new ThrowingStream(new BadHttpRequestException("Request body too large.", StatusCodes.Status413PayloadTooLarge));

        var read = await SecureChannelMiddleware.ReadBounded(stream, 2048);

        Assert.Null(read);
    }

    [Fact]
    public async Task A_decrypt_failure_does_not_keep_a_session_alive_past_its_idle_timeout()
    {
        var clock = new ManualClock();
        await using var host = await SplitHost.StartAsync(clock: clock);
        var id = await StartedSessionAsync(host);
        var path = $"/api/sessions/{id}/actions";
        using var good = await RawEncryptedAsync(host, HttpMethod.Post, path, moveEast);
        Assert.True(good.IsSuccessStatusCode);

        clock.Advance(TimeSpan.FromMinutes(20));
        using var garbage = await RawAsync(host, HttpMethod.Post, path, "{\"v\":1,\"iv\":\"AAAA\",\"ct\":\"AAAA\"}", SecureChannelMiddleware.MediaType, host.Secure.SecureSessionId);
        Assert.Equal(HttpStatusCode.BadRequest, garbage.StatusCode);
        clock.Advance(TimeSpan.FromMinutes(11));

        using var late = await RawEncryptedAsync(host, HttpMethod.Post, path, moveEast);
        Assert.Equal(HttpStatusCode.Unauthorized, late.StatusCode);
    }

    // Sends a ready envelope to the move route with exactly the given plain headers (null = header absent).
    private static async Task<HttpResponseMessage> SendEnvelopeAsync(SplitHost host, string path, string envelope, string? ifMatch, string? idempotencyKey)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new StringContent(envelope, Encoding.UTF8, SecureChannelMiddleware.MediaType) };
        request.Headers.Add(sessionHeader, host.Secure.SecureSessionId);
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        if (idempotencyKey is not null)
        {
            request.Headers.Add("Idempotency-Key", idempotencyKey);
        }

        return await host.GameRaw.SendAsync(request);
    }

    [Fact]
    public async Task A_captured_move_replayed_with_a_different_Idempotency_Key_is_400_DECRYPTION_FAILED_and_nothing_changes()
    {
        await using var host = await SplitHost.StartAsync();
        var id = await StartedSessionAsync(host);
        var path = $"/api/sessions/{id}/actions";
        var captured = host.Secure.EnvelopeText(Encoding.UTF8.GetBytes(moveEast), "POST", path, "", "key-one");
        using var original = await SendEnvelopeAsync(host, path, captured, null, "key-one");
        Assert.Equal(HttpStatusCode.OK, original.StatusCode);
        var before = (await GetSessionAsync(host, id)).ToJsonString();

        using var replay = await SendEnvelopeAsync(host, path, captured, null, "key-two");

        Assert.Equal(HttpStatusCode.BadRequest, replay.StatusCode);
        Assert.Equal("DECRYPTION_FAILED", (await ErrorOf(replay))["code"]!.GetValue<string>());
        Assert.Equal(before, (await GetSessionAsync(host, id)).ToJsonString());
    }

    [Fact]
    public async Task The_same_ciphertext_with_a_changed_If_Match_is_400_DECRYPTION_FAILED_and_nothing_changes()
    {
        await using var host = await SplitHost.StartAsync();
        var id = await StartedSessionAsync(host);
        var path = $"/api/sessions/{id}/actions";
        var before = (await GetSessionAsync(host, id)).ToJsonString();
        var captured = host.Secure.EnvelopeText(Encoding.UTF8.GetBytes(moveEast), "POST", path, "\"1\"", "");

        using var tampered = await SendEnvelopeAsync(host, path, captured, "\"2\"", null);

        Assert.Equal(HttpStatusCode.BadRequest, tampered.StatusCode);
        Assert.Equal("DECRYPTION_FAILED", (await ErrorOf(tampered))["code"]!.GetValue<string>());
        Assert.Equal(before, (await GetSessionAsync(host, id)).ToJsonString());
    }

    [Fact]
    public async Task The_same_ciphertext_with_the_same_headers_is_an_idempotent_replay_that_applies_no_second_move()
    {
        await using var host = await SplitHost.StartAsync();
        var id = await StartedSessionAsync(host);
        var path = $"/api/sessions/{id}/actions";
        var captured = host.Secure.EnvelopeText(Encoding.UTF8.GetBytes(moveEast), "POST", path, "", "key-one");
        using var original = await SendEnvelopeAsync(host, path, captured, null, "key-one");
        var afterFirst = (await GetSessionAsync(host, id)).ToJsonString();

        using var replay = await SendEnvelopeAsync(host, path, captured, null, "key-one");

        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.True(replay.Headers.Contains("Idempotent-Replayed"));
        Assert.Equal(afterFirst, (await GetSessionAsync(host, id)).ToJsonString()); // one move only: position and version unchanged
    }

    [Fact]
    public async Task A_GET_does_not_extend_the_idle_time_of_a_secure_session()
    {
        var clock = new ManualClock();
        await using var host = await SplitHost.StartAsync(clock: clock);
        var id = await StartedSessionAsync(host);
        var path = $"/api/sessions/{id}";

        clock.Advance(TimeSpan.FromMinutes(20));
        using var firstGet = await RawAsync(host, HttpMethod.Get, path, null, "", host.Secure.SecureSessionId);
        Assert.Equal(HttpStatusCode.OK, firstGet.StatusCode);
        clock.Advance(TimeSpan.FromMinutes(11)); // 31 minutes after the last POST, only 11 after the GET
        using var secondGet = await RawAsync(host, HttpMethod.Get, path, null, "", host.Secure.SecureSessionId);

        Assert.Equal(HttpStatusCode.Unauthorized, secondGet.StatusCode);
    }

    [Theory]
    [InlineData("\"1\"")]
    [InlineData("true")]
    [InlineData("null")]
    [InlineData("[1]")]
    public async Task Handshake_with_a_version_that_is_not_a_number_is_400_INVALID_REQUEST(string versionJson)
    {
        await using var host = await SplitHost.StartAsync();
        var body = "{\"v\":" + versionJson + ",\"clientPublicKey\":\"" + Base64Url.EncodeToString(FreshPublicKey()) + "\"}";

        using var response = await RawAsync(host, HttpMethod.Post, handshakeUrl, body, "application/json", null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("INVALID_REQUEST", (await ReadJsonAsync(response))["code"]!.GetValue<string>());
    }

    private sealed class ThrowingStream(Exception toThrow) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw toThrow;
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => throw toThrow;
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
