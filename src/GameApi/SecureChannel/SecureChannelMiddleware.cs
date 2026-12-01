using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Academy.Shared;
using Microsoft.Net.Http.Headers;

namespace Academy.Api.SecureChannel;

/// <summary>Marks a route as one that must be called through the secure channel (like ActionEndpointMarker, it only carries a flag).</summary>
public sealed class SecureRouteMarker
{
    public static readonly SecureRouteMarker Instance = new();
}

/// <summary>The body of every encrypted request and response (wire contract v1, ADR 0019).</summary>
public sealed record SecureEnvelope(int V, string Iv, string Ct);

/// <summary>The error codes of the secure channel (the shared ones, such as INVALID_REQUEST, are in ErrorCodes).</summary>
public static class SecureErrorCodes
{
    public const string EncryptionRequired = "ENCRYPTION_REQUIRED";
    public const string SecureSessionUnknown = "SECURE_SESSION_UNKNOWN";
    public const string DecryptionFailed = "DECRYPTION_FAILED";
}

/// <summary>
/// The secure channel (ADR 0019): on a route marked as required it finds the session's keys, decrypts the request body, lets the
/// route see the plain body, then encrypts the answer. It sits after the size limit and before the error mapping, so a mapped error
/// (409, 412, 503 ...) is encrypted like a success. The route code never sees ciphertext. Failures before decryption are plain
/// errors (no game data in them) and nothing is stored.
/// </summary>
public static class SecureChannelMiddleware
{
    public const string SessionHeader = "X-Secure-Session";
    public const string MediaType = "application/vnd.gfq.secure+json";
    public const int WireVersion = 1;

    // Why 2 KB: a 1 KB plain body grows by a third in base64url, plus the envelope fields, so 2 KB holds the largest legal body.
    public const int MaximumEncryptedBodyBytes = 2048;

    // Why 64 KiB: a session answer is about 1 KB; this only stops a bug from making us buffer something huge.
    public const int MaximumBufferedResponseBytes = 64 * 1024;

    private const string decryptionFailedMessage = "The request could not be decrypted; nothing was changed.";
    private const string encryptionRequiredMessage = "This route needs an encrypted body: start a secure session at POST /api/secure/handshake first.";
    private const string unknownSessionMessage = "The secure session is unknown or expired; start a new one at POST /api/secure/handshake.";

    private static readonly Regex sessionIdPattern = new("^[0-9a-f]{32}$", RegexOptions.Compiled);

    /// <summary>Adds the secure channel to the pipeline.</summary>
    public static IApplicationBuilder UseSecureChannel(this IApplicationBuilder app)
    {
        return app.Use(async (context, next) =>
        {
            if (context.GetEndpoint()?.Metadata.GetMetadata<SecureRouteMarker>() is null)
            {
                await next(context);
                return;
            }

            await Handle(context, next);
        });
    }

    /// <summary>Marks a route as one that requires the secure channel.</summary>
    public static RouteHandlerBuilder RequireSecureChannel(this RouteHandlerBuilder route)
    {
        return route.WithMetadata(SecureRouteMarker.Instance);
    }

    private static async Task Handle(HttpContext context, RequestDelegate next)
    {
        var hasBody = HttpMethods.IsPost(context.Request.Method);
        if (!context.Request.Headers.TryGetValue(SessionHeader, out var headerValues) || (hasBody && !IsSecureContentType(context.Request.ContentType)))
        {
            await Refuse(context, StatusCodes.Status400BadRequest, SecureErrorCodes.EncryptionRequired, encryptionRequiredMessage);
            return;
        }

        var sessionId = headerValues.ToString();
        var table = context.RequestServices.GetRequiredService<SecureSessionTable>();
        if (!sessionIdPattern.IsMatch(sessionId) || !table.TryPeek(sessionId, out var keys))
        {
            await Refuse(context, StatusCodes.Status401Unauthorized, SecureErrorCodes.SecureSessionUnknown, unknownSessionMessage);
            return;
        }

        var path = context.Request.Path.Value ?? "";
        // The answer is tied to method and path only; the request is also tied to the two plain headers that steer the move (ADR 0019 amendment 2).
        var responseAad = SecureChannelCrypto.Aad(context.Request.Method, path);
        var requestAad = SecureChannelCrypto.RequestAad(context.Request.Method, path, HeaderOrEmpty(context, HeaderNames.IfMatch), HeaderOrEmpty(context, IdempotencyRules.KeyHeader));
        byte[] plainRequest = [];
        if (hasBody)
        {
            var encrypted = await ReadBounded(context.Request.Body, MaximumEncryptedBodyBytes);
            if (encrypted is null)
            {
                await RequestSizeLimit.Refuse(context);
                return;
            }

            if (!TryOpenEnvelope(encrypted, keys.Request, requestAad, out plainRequest))
            {
                context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Academy.Api.SecureChannel").LogWarning(
                    "Decryption failed for {RequestId}: {Code}, secure session {SecureSessionId}", context.TraceIdentifier, SecureErrorCodes.DecryptionFailed, sessionId);
                await Refuse(context, StatusCodes.Status400BadRequest, SecureErrorCodes.DecryptionFailed, decryptionFailedMessage);
                return;
            }

            table.Touch(sessionId); // the request is genuine: only now does the idle time start again
        }

        // The route reads the plain body as if no encryption existed.
        context.Request.Body = new MemoryStream(plainRequest);
        context.Request.ContentLength = plainRequest.Length;
        context.Request.ContentType = "application/json";

        var realBody = context.Response.Body;
        using var buffer = new MemoryStream();
        context.Response.Body = buffer;
        try
        {
            if (plainRequest.Length > RequestLimits.GameApiMaximumBodyBytes)
            {
                await RequestSizeLimit.Refuse(context); // the plain limit still applies after decryption; the answer is encrypted
            }
            else
            {
                await next(context);
            }
            // A GET never restarts the idle time: the session id travels in plain, so it is no proof of holding the key (ADR 0019 amendment 2).
        }
        finally
        {
            context.Response.Body = realBody;
        }

        await WriteEncrypted(context, buffer.ToArray(), keys.Response, responseAad, sessionId);
    }

    // The exact header text as received; an absent header is an empty field (the browser builds the same AAD).
    private static string HeaderOrEmpty(HttpContext context, string name)
    {
        return context.Request.Headers.TryGetValue(name, out var values) ? values.ToString() : "";
    }

    private static async Task WriteEncrypted(HttpContext context, byte[] plainResponse, byte[] responseKey, byte[] aad, string sessionId)
    {
        if (plainResponse.Length == 0)
        {
            return;
        }

        if (plainResponse.Length > MaximumBufferedResponseBytes)
        {
            context.Response.Clear();
            await ErrorResponse.Create(context, StatusCodes.Status500InternalServerError, ErrorCodes.InternalError, "Unexpected server error.").ExecuteAsync(context);
            return;
        }

        var iv = RandomNumberGenerator.GetBytes(SecureChannelCrypto.IvBytes);
        var ciphertext = SecureChannelCrypto.Encrypt(responseKey, iv, aad, plainResponse);
        var envelope = JsonSerializer.SerializeToUtf8Bytes(new SecureEnvelope(WireVersion, Base64Url.EncodeToString(iv), Base64Url.EncodeToString(ciphertext)), JsonOptions.Web);
        context.Response.ContentType = MediaType;
        context.Response.ContentLength = envelope.Length;
        context.Response.Headers[SessionHeader] = sessionId;
        await context.Response.Body.WriteAsync(envelope);
    }

    private static bool TryOpenEnvelope(byte[] body, byte[] requestKey, byte[] aad, out byte[] plain)
    {
        plain = [];
        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("v", out var version) || !version.TryGetInt32(out var versionNumber) || versionNumber != WireVersion
                || !root.TryGetProperty("iv", out var ivText) || ivText.ValueKind != JsonValueKind.String
                || !root.TryGetProperty("ct", out var ctText) || ctText.ValueKind != JsonValueKind.String)
            {
                return false;
            }

            var iv = Base64Url.DecodeFromChars(ivText.GetString()!);
            var ciphertext = Base64Url.DecodeFromChars(ctText.GetString()!);
            return SecureChannelCrypto.TryDecrypt(requestKey, iv, ciphertext, aad, out plain);
        }
        catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException)
        {
            return false; // not JSON, or not base64url: the same single answer as a bad tag
        }
    }

    /// <summary>Reads at most limit bytes; null when the stream holds more (the body is too large).</summary>
    public static async Task<byte[]?> ReadBounded(Stream body, int limit)
    {
        using var memory = new MemoryStream();
        var chunk = new byte[1024];
        int read;
        try
        {
            while ((read = await body.ReadAsync(chunk)) > 0)
            {
                memory.Write(chunk, 0, read);
                if (memory.Length > limit)
                {
                    return null;
                }
            }
        }
        catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            return null; // the real server counted a chunked body past its limit while we read; same answer as ours
        }

        return memory.ToArray();
    }

    private static bool IsSecureContentType(string? contentType)
    {
        return MediaTypeHeaderValue.TryParse(contentType, out var parsed)
            && string.Equals(parsed.MediaType.Value, MediaType, StringComparison.OrdinalIgnoreCase);
    }

    private static Task Refuse(HttpContext context, int status, string code, string message)
    {
        return ErrorResponse.Create(context, status, code, message).ExecuteAsync(context);
    }
}
