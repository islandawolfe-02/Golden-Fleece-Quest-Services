namespace Academy.Api;

// >>> P5 owned: step 11 (ADR 0006), every number of the timeout, retry and breaker around the calls to the session-store, in one place
/// <summary>
/// The timeout, retry and circuit breaker numbers for the game-api to session-store calls (plan 3.7). One record, so
/// a test can use the same class with small values and never wait for a real delay.
/// </summary>
public sealed record StoreResilienceSettings
{
    // Why 1 s: a one-row SQLite read takes milliseconds, so a second only ends a hung pod without making the player wait.
    public TimeSpan ReadAttemptTimeout { get; init; } = TimeSpan.FromSeconds(1);

    // Why 2: a pod restart blip clears in about a second; more retries add waiting, not success.
    public int ReadRetryCount { get; init; } = 2;

    // Why 100 ms, doubling, with jitter: the jitter stops several retries landing at the same moment.
    public TimeSpan ReadRetryBaseDelay { get; init; } = TimeSpan.FromMilliseconds(100);

    // Why 3.5 s: three tries of 1 s plus the two short delays.
    public TimeSpan ReadTotalTimeout { get; init; } = TimeSpan.FromSeconds(3.5);

    // Why 2 s: a write includes the fsync and the key cleanup, so more than a read, still far below the player's patience.
    // A write is never retried (a blind retry is the double-move risk); the UI re-sends with the same Idempotency-Key instead.
    public TimeSpan WriteAttemptTimeout { get; init; } = TimeSpan.FromSeconds(2);

    // Why 0.5: open when half of the calls in the window failed.
    public double BreakerFailureRatio { get; init; } = 0.5;

    // Why 3: do not open on one failure in a quiet minute. One breaker guards reads and writes (a dead store is dead for
    // both), so the lower of the plan's two numbers (reads 5, writes 3) is used.
    public int BreakerMinimumThroughput { get; init; } = 3;

    // Why 30 s: a window long enough to see a pattern.
    public TimeSpan BreakerSamplingDuration { get; init; } = TimeSpan.FromSeconds(30);

    // Why 10 s: a Recreate pod should be back in seconds. This is also the Retry-After the player is given.
    public TimeSpan BreakerBreakDuration { get; init; } = TimeSpan.FromSeconds(10);

    // Why 5 s of margin: the HttpClient's own limit is only a last backstop. It must stay above the longest path through the
    // pipeline, or it would cut a retrying read short; the margin only has to cover scheduling, not a real wait.
    private static readonly TimeSpan backstopMargin = TimeSpan.FromSeconds(5);

    /// <summary>The HttpClient's own timeout: the longest pipeline path (all read tries, or one write) plus the margin. Derived, so it follows the numbers above.</summary>
    public TimeSpan BackstopTimeout => (ReadTotalTimeout > WriteAttemptTimeout ? ReadTotalTimeout : WriteAttemptTimeout) + backstopMargin;

    /// <summary>The production values.</summary>
    public static StoreResilienceSettings Default { get; } = new();
}
// <<< P5 owned
