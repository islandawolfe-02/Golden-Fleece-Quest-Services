namespace Academy.Hint;

/// <summary>
/// The timeout, retry and circuit breaker numbers for the hint to model calls (plan 3.7). One record, so a test can use
/// the same class with small values and never wait for a real delay.
/// </summary>
public sealed record ModelResilienceSettings
{
    // Why 800 ms: longer than the gateway's read timeout (about 300 ms) plus connect time, so the gateway's 504 is the
    // normal signal and this timeout is only the backstop.
    public TimeSpan AttemptTimeout { get; init; } = TimeSpan.FromMilliseconds(800);

    // Why 1: a short blip (502, 503, a refused connection) may clear at once; more retries only add waiting.
    public int RetryCount { get; init; } = 1;

    // Why 100 ms with jitter: a pause long enough for a blip to clear, short enough to stay inside the overall deadline.
    public TimeSpan RetryBaseDelay { get; init; } = TimeSpan.FromMilliseconds(100);

    // Why 2 s: after this the hint answers with the fallback, whatever the model is doing. One retry takes at most 800 + 100 + 800 = 1.7 s.
    public TimeSpan OverallDeadline { get; init; } = TimeSpan.FromSeconds(2);

    // Why 0.5: open when half of the calls in the window failed.
    public double BreakerFailureRatio { get; init; } = 0.5;

    // Why 3: few hints are asked, so a low minimum; one failure in a quiet minute must not open the breaker.
    public int BreakerMinimumThroughput { get; init; } = 3;

    // Why 30 s: a window long enough to see a pattern.
    public TimeSpan BreakerSamplingDuration { get; init; } = TimeSpan.FromSeconds(30);

    // Why 15 s: long enough for a slow model to recover, short enough that the player gets real hints again soon.
    public TimeSpan BreakerBreakDuration { get; init; } = TimeSpan.FromSeconds(15);

    // Why 16 KB: a hint answer is under 1 KB, so a bigger reply is a fault, and the cap stops a runaway reply filling a small pod.
    public int MaximumResponseBytes { get; init; } = 16 * 1024;

    /// <summary>The production values.</summary>
    public static ModelResilienceSettings Default { get; } = new();
}
