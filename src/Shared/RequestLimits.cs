namespace Academy.Shared;

/// <summary>
/// The largest request body each service accepts, in bytes (plan 3.8). Proposals until the load test on the Mac; the
/// edge limit is a little smaller, so the edge proxy answers first (ARCHITECTURE.md 17.4).
/// </summary>
public static class RequestLimits
{
    // Why 1 KB: a move body is about 40 bytes, so this is 25 times the largest legal body.
    public const int GameApiMaximumBodyBytes = 1024;

    // Why 32 KB: a board is about 1 KB, but a save may also carry the stored answer of an idempotency key (up to 16 KiB
    // of text, which JSON escaping can make longer), so 16 KB would be too tight.
    public const int StoreMaximumBodyBytes = 32 * 1024;

    // Why 16 KB: the board plus the state is about 1 KB.
    public const int HintMaximumBodyBytes = 16 * 1024;
}
