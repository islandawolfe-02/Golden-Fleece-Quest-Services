namespace Academy.Api;

// >>> P5 owned: O5, the supplied TrainingFailures class (was in Plumbing.cs) moved to its own file, behaviour unchanged
/// <summary>
/// Turns on the after-write teaching failure for one request when TRAINING_FAILURES=1. game-api only passes the
/// request on; the session-store has its own switch and decides whether to honour it.
/// </summary>
public sealed class TrainingFailures(bool enabled)
{
    public const string Header = "X-Training-Failure";

    private const string afterWriteValue = "after-write";

    public bool Enabled { get; } = enabled;

    public bool Requested(HttpContext context)
    {
        return Enabled && string.Equals(context.Request.Headers[Header], afterWriteValue, StringComparison.OrdinalIgnoreCase);
    }
}
// <<< P5 owned
