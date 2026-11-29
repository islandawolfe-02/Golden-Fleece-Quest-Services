namespace Academy.Hint.Tests;

/// <summary>A clock that only moves when a test says so (the circuit breaker reads it to decide when to try the model again).</summary>
internal sealed class ManualClock : TimeProvider
{
    // Any fixed start works: only the distance between two readings matters.
    private DateTimeOffset now = new(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow()
    {
        return now;
    }

    internal void Advance(TimeSpan amount)
    {
        now += amount;
    }
}
