using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Academy.Shared;

/// <summary>
/// The small pure rules behind the Idempotency-Key of ADR-0007: which keys are allowed, what makes two requests "the
/// same request", and when a stored key is too old. No I/O and no clock: the time comes in as a value.
/// </summary>
public static class IdempotencyRules
{
    /// <summary>The request header that carries the key.</summary>
    public const string KeyHeader = "Idempotency-Key";

    /// <summary>The response header that marks an answer as a replay (a widely used convention, not a standard).</summary>
    public const string ReplayedHeader = "Idempotent-Replayed";

    // Why 24 hours: long enough to cover any realistic retry or a browser left open overnight, short enough that the
    // table stays tiny on the 1Gi volume (ADR-0007).
    private static readonly TimeSpan retention = TimeSpan.FromHours(24);

    // A SHA-256 hash written as hexadecimal text is 64 characters (2 per byte, 32 bytes).
    private const int hashTextLength = 64;

    // Why a cap: a stored answer is one session envelope (about 2 KB), so anything near this size is not a real answer.
    private const int largestStoredAnswerLength = 16 * 1024;

    // Only an accepted move is ever stored (a rejection writes nothing, not even a key; ADR-0007), and that is a 200.
    private const int storedAnswerStatus = 200;

    /// <summary>True when the key is 1 to 64 letters, digits, dots, underscores or dashes (the same rule as the request id).</summary>
    public static bool IsValidKey(string? key)
    {
        return key is not null && LabHeaders.IsSafeId(key);
    }

    /// <summary>
    /// The text two requests are compared by: the type and the direction, so spacing in the JSON does not matter.
    /// If-Match is deliberately NOT part of it: it says which version the client saw, not what the client asked for, so a
    /// resend of the same move with a different If-Match is still the same request and is replayed.
    /// </summary>
    public static string CanonicalBody(string type, string direction)
    {
        return type + ":" + direction;
    }

    /// <summary>The SHA-256 of the text as 64 lowercase hexadecimal characters.</summary>
    public static string HashBody(string text)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(text));
        return Convert.ToHexStringLower(bytes);
    }

    /// <summary>True for exactly what HashBody produces: 64 lowercase hexadecimal characters.</summary>
    public static bool IsValidHash(string? hash)
    {
        if (hash is null || hash.Length != hashTextLength)
        {
            return false;
        }

        foreach (var character in hash)
        {
            var isDigit = character >= '0' && character <= '9';
            var isLowerHex = character >= 'a' && character <= 'f';
            if (!isDigit && !isLowerHex)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>True when the record the game-api sends to the store is well formed (a trust boundary).</summary>
    public static bool IsValidRecord(IdempotencyRecord? record)
    {
        return record is not null
            && IsValidKey(record.Key)
            && IsValidHash(record.BodyHash)
            && record.ResponseStatus == storedAnswerStatus
            && !string.IsNullOrEmpty(record.ResponseBody)
            && record.ResponseBody.Length <= largestStoredAnswerLength
            && IsJsonObject(record.ResponseBody);
    }

    // A replay sends the stored text back as JSON, and a stored answer is a session envelope, so only a JSON object can be one.
    private static bool IsJsonObject(string text)
    {
        try
        {
            using var document = JsonDocument.Parse(text);
            return document.RootElement.ValueKind == JsonValueKind.Object;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>The oldest creation time a key may have at this moment (24 hours ago) and still count.</summary>
    public static DateTime ExpiryCutoff(DateTime nowUtc)
    {
        return nowUtc - retention;
    }

    /// <summary>True when the key is older than 24 hours: it then behaves like a new key.</summary>
    public static bool IsExpired(DateTime createdAtUtc, DateTime nowUtc)
    {
        return createdAtUtc < ExpiryCutoff(nowUtc);
    }
}
