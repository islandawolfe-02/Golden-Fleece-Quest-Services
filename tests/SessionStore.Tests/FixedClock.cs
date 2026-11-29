namespace Academy.SessionStore.Tests;

/// <summary>A clock a test sets by hand, so key expiry never depends on the real time or on sleeping.</summary>
internal sealed class FixedClock(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset now = start;

    /// <summary>Moves the clock forward.</summary>
    internal void Advance(TimeSpan amount)
    {
        now += amount;
    }

    public override DateTimeOffset GetUtcNow()
    {
        return now;
    }
}
