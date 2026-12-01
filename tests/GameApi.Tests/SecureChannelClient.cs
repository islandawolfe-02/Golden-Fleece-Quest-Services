using System.Buffers.Text;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Academy.Api.SecureChannel;

namespace Academy.Api.Tests;

/// <summary>
/// The browser's side of the secure channel (ADR 0019) for tests. It sits in front of a game-api client: the first call to a
/// required route does the handshake, then every body is encrypted and every encrypted answer is decrypted, so a test reads and
/// writes plain JSON as before. Any other route (health, OpenAPI, the handshake itself) passes through untouched.
/// </summary>
internal sealed partial class SecureChannelClient : DelegatingHandler
{
    private const string handshakePath = "/api/secure/handshake";

    private readonly SemaphoreSlim handshakeGate = new(1, 1);
    private string? secureSessionId;
    private byte[] requestKey = [];
    private byte[] responseKey = [];

    // The five required routes of ADR 0019, matched like the server routing (case does not matter, a trailing slash is fine).
    [GeneratedRegex(@"^/api/(sessions|sessions/[^/]+/actions|sessions/[^/]+/hint)/?$", RegexOptions.IgnoreCase)]
    private static partial Regex RequiredPostRoutes();

    [GeneratedRegex(@"^/api/(sessions|boards)/[^/]+/?$", RegexOptions.IgnoreCase)]
    private static partial Regex RequiredGetRoutes();

    /// <summary>The secure session id of the last handshake (null before the first one).</summary>
    internal string? SecureSessionId => secureSessionId;

    /// <summary>Forgets the keys, so the next call does a new handshake.</summary>
    internal void Forget() => secureSessionId = null;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.IsAbsoluteUri ? request.RequestUri.AbsolutePath : request.RequestUri.OriginalString.Split('?')[0];
        var unescapedPath = Uri.UnescapeDataString(path);
        var required = request.Method == HttpMethod.Post ? RequiredPostRoutes().IsMatch(unescapedPath)
            : request.Method == HttpMethod.Get && RequiredGetRoutes().IsMatch(unescapedPath);
        if (!required)
        {
            return await base.SendAsync(request, cancellationToken);
        }

        await EnsureHandshakeAsync(request.RequestUri!, cancellationToken);
        var plain = request.Content is null ? [] : await request.Content.ReadAsByteArrayAsync(cancellationToken);
        if (request.Method == HttpMethod.Post)
        {
            var body = plain.Length == 0 ? Encoding.UTF8.GetBytes("{}") : plain;
            request.Content = new StringContent(EnvelopeText(body, request.Method.Method, unescapedPath, HeaderOrEmpty(request, "If-Match"), HeaderOrEmpty(request, "Idempotency-Key")), Encoding.UTF8, SecureChannelMiddleware.MediaType);
        }

        request.Headers.Remove(SecureChannelMiddleware.SessionHeader);
        request.Headers.Add(SecureChannelMiddleware.SessionHeader, secureSessionId);
        var response = await base.SendAsync(request, cancellationToken);
        return await DecryptAsync(response, request.Method.Method, unescapedPath, cancellationToken);
    }

    private async Task EnsureHandshakeAsync(Uri requestUri, CancellationToken cancellationToken)
    {
        await handshakeGate.WaitAsync(cancellationToken);
        try
        {
            if (secureSessionId is not null)
            {
                return;
            }

            using var client = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
            var json = new JsonObject { ["v"] = 1, ["clientPublicKey"] = Base64Url.EncodeToString(SecureChannelCrypto.PublicKeyOf(client)) };
            using var handshake = new HttpRequestMessage(HttpMethod.Post, new Uri(requestUri, handshakePath)) { Content = new StringContent(json.ToJsonString(), Encoding.UTF8, "application/json") };
            using var answer = await base.SendAsync(handshake, cancellationToken);
            answer.EnsureSuccessStatusCode();
            var reply = JsonNode.Parse(await answer.Content.ReadAsStringAsync(cancellationToken))!;
            var id = reply["secureSessionId"]!.GetValue<string>();
            if (!SecureChannelCrypto.TryDeriveSharedSecret(client, Base64Url.DecodeFromChars(reply["serverPublicKey"]!.GetValue<string>()), out var secret))
            {
                throw new InvalidOperationException("The server public key was refused.");
            }

            var keys = SecureChannelCrypto.DeriveKeys(secret, Base64Url.DecodeFromChars(reply["salt"]!.GetValue<string>()), id);
            requestKey = keys.Request;
            responseKey = keys.Response;
            secureSessionId = id;
        }
        finally
        {
            handshakeGate.Release();
        }
    }

    // The exact header text the request carries (absent = empty), the same way the server reads it.
    private static string HeaderOrEmpty(HttpRequestMessage request, string name)
    {
        return request.Headers.TryGetValues(name, out var values) ? string.Join(",", values) : "";
    }

    internal string EnvelopeText(byte[] plain, string method, string path, string ifMatch = "", string idempotencyKey = "")
    {
        var iv = RandomNumberGenerator.GetBytes(SecureChannelCrypto.IvBytes);
        var ciphertext = SecureChannelCrypto.Encrypt(requestKey, iv, SecureChannelCrypto.RequestAad(method, path, ifMatch, idempotencyKey), plain);
        return new JsonObject { ["v"] = 1, ["iv"] = Base64Url.EncodeToString(iv), ["ct"] = Base64Url.EncodeToString(ciphertext) }.ToJsonString();
    }

    /// <summary>Opens an encrypted answer body (its text) the way the browser would; used by tests that send raw requests.</summary>
    internal byte[] Open(string envelopeText, string method, string path)
    {
        var envelope = JsonNode.Parse(envelopeText)!;
        var iv = Base64Url.DecodeFromChars(envelope["iv"]!.GetValue<string>());
        var ciphertext = Base64Url.DecodeFromChars(envelope["ct"]!.GetValue<string>());
        return SecureChannelCrypto.TryDecrypt(responseKey, iv, ciphertext, SecureChannelCrypto.Aad(method, path), out var plain)
            ? plain
            : throw new InvalidOperationException("A secure answer could not be decrypted.");
    }

    private async Task<HttpResponseMessage> DecryptAsync(HttpResponseMessage response, string method, string path, CancellationToken cancellationToken)
    {
        if (response.Content.Headers.ContentType?.MediaType != SecureChannelMiddleware.MediaType)
        {
            return response;
        }

        var envelope = JsonNode.Parse(await response.Content.ReadAsStringAsync(cancellationToken))!;
        var iv = Base64Url.DecodeFromChars(envelope["iv"]!.GetValue<string>());
        var ciphertext = Base64Url.DecodeFromChars(envelope["ct"]!.GetValue<string>());
        if (!SecureChannelCrypto.TryDecrypt(responseKey, iv, ciphertext, SecureChannelCrypto.Aad(method, path), out var plain))
        {
            throw new InvalidOperationException("A secure answer could not be decrypted.");
        }

        response.Content = new ByteArrayContent(plain);
        response.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        return response;
    }
}
