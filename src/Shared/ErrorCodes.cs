namespace Academy.Shared;

/// <summary>The error codes the services return. One list, so a typo cannot create a new code.</summary>
public static class ErrorCodes
{
    public const string InvalidRequest = "INVALID_REQUEST";
    public const string NotFound = "NOT_FOUND";
    public const string SessionExists = "SESSION_EXISTS";
    public const string StaleVersion = "STALE_VERSION";
    public const string IdempotencyKeyReused = "IDEMPOTENCY_KEY_REUSED";
    public const string SaveFailed = "SAVE_FAILED";
    public const string StoreUnavailable = "STORE_UNAVAILABLE";
    public const string InternalError = "INTERNAL_ERROR";
    public const string PayloadTooLarge = "PAYLOAD_TOO_LARGE";
    public const string TooManyRequests = "TOO_MANY_REQUESTS";
}
