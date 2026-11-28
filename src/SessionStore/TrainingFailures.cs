namespace Academy.SessionStore;

/// <summary>
/// The switch of this store for the after-write teaching failure (TRAINING_FAILURES=1). A request can ask for the
/// failure, but only a store started with this switch on will honour it.
/// </summary>
public sealed class TrainingFailures(bool enabled)
{
    public bool Enabled { get; } = enabled;
}
