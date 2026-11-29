namespace Academy.Shared;

/// <summary>
/// Timing numbers that two services must agree on, kept in one place so they cannot drift apart. The session-store
/// waits this long for the database write lock; game-api's write attempt timeout must stay clearly longer (a test checks it).
/// </summary>
public static class StoreTimings
{
    // How long a save waits for the database write lock before the store gives up and answers 503 STORE_UNAVAILABLE.
    // Why 5 now: the value before step 13a, kept so the step-13a test fails first.
    public const int DatabaseLockWaitSeconds = 5;
}
