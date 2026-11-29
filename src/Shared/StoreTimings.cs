namespace Academy.Shared;

/// <summary>
/// Timing numbers that two services must agree on, kept in one place so they cannot drift apart. The session-store
/// waits this long for the database write lock; game-api's write attempt timeout must stay clearly longer (a test checks it).
/// </summary>
public static class StoreTimings
{
    // How long a save waits for the database write lock before the store gives up and answers 503 STORE_UNAVAILABLE.
    // Why 1: saving one row takes milliseconds, so one second only ends a request stuck behind a hung writer. It must stay
    // at most half of game-api's write attempt timeout (2 s, StoreResilienceSettings), so the store gives its own
    // "busy, nothing was changed" answer before game-api gives up and has to say "result unknown".
    public const int DatabaseLockWaitSeconds = 1;
}
