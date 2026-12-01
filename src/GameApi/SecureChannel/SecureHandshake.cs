using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text.Json;
using Academy.Shared;

namespace Academy.Api.SecureChannel;

/// <summary>Body of POST /api/secure/handshake (plain JSON): the browser's fresh ECDH public key.</summary>
public sealed record HandshakeBody(int V, string ClientPublicKey);

/// <summary>Answer of the handshake: the server's fresh public key, the salt and the id of the new secure session.</summary>
public sealed record HandshakeReply(int V, string SecureSessionId, string ServerPublicKey, string Salt, int ExpiresInSeconds);

/// <summary>
/// POST /api/secure/handshake (ADR 0019). A fresh server key pair is made for each handshake and thrown away at once; only the two
/// derived keys are kept, in memory. A rejection stores nothing.
/// </summary>
public static class SecureHandshake
{
    // Why 1 KB: the body is about 120 bytes.
    private const int maximumBodyBytes = 1024;
    private const int idBytes = 16;
    private const string invalidMessage = "Expected { \"v\": 1, \"clientPublicKey\": \"<65 bytes, base64url>\" } with a valid P-256 point.";

    public static async Task<IResult> Handle(HttpContext context, SecureSessionTable table)
    {
        var raw = await SecureChannelMiddleware.ReadBounded(context.Request.Body, maximumBodyBytes);
        if (raw is null)
        {
            return ErrorResponse.Create(context, StatusCodes.Status413PayloadTooLarge, ErrorCodes.PayloadTooLarge, "The request body is too large; nothing was changed.");
        }

        if (!TryReadClientKey(raw, out var clientKey))
        {
            return Invalid(context);
        }

        using var serverKey = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        if (!SecureChannelCrypto.TryDeriveSharedSecret(serverKey, clientKey, out var secret))
        {
            return Invalid(context);
        }

        var secureSessionId = Convert.ToHexString(RandomNumberGenerator.GetBytes(idBytes)).ToLowerInvariant();
        var salt = RandomNumberGenerator.GetBytes(SecureChannelCrypto.SaltBytes);
        table.Add(secureSessionId, SecureChannelCrypto.DeriveKeys(secret, salt, secureSessionId));

        var reply = new HandshakeReply(SecureChannelMiddleware.WireVersion, secureSessionId, Base64Url.EncodeToString(SecureChannelCrypto.PublicKeyOf(serverKey)),
            Base64Url.EncodeToString(salt), (int)SecureSessionTable.IdleTimeout.TotalSeconds);
        return Results.Json(reply, JsonOptions.Web);
    }

    private static bool TryReadClientKey(byte[] raw, out byte[] clientKey)
    {
        clientKey = [];
        try
        {
            using var document = JsonDocument.Parse(raw);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("v", out var version) || version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var versionNumber) || versionNumber != SecureChannelMiddleware.WireVersion
                || !root.TryGetProperty("clientPublicKey", out var key) || key.ValueKind != JsonValueKind.String)
            {
                return false;
            }

            clientKey = Base64Url.DecodeFromChars(key.GetString()!);
            return clientKey.Length == SecureChannelCrypto.PublicKeyBytes;
        }
        catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException)
        {
            return false; // InvalidOperationException: a field of the wrong JSON type, such as "v": "1"
        }
    }

    private static IResult Invalid(HttpContext context)
    {
        return ErrorResponse.Create(context, StatusCodes.Status400BadRequest, ErrorCodes.InvalidRequest, invalidMessage);
    }
}
