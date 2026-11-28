namespace Academy.Api;

// >>> P5 owned: O5, the supplied RequestGate (was in Plumbing.cs) moved to its own file, behaviour unchanged
/// <summary>
/// Serialises API requests in this single training host. It is not a multi-instance
/// database concurrency solution.
/// </summary>
public sealed class RequestGate
{
    private readonly SemaphoreSlim gate = new(1, 1);

    public async Task RunAsync(Func<Task> work)
    {
        await gate.WaitAsync();
        try
        {
            await work();
        }
        finally
        {
            gate.Release();
        }
    }
}
// <<< P5 owned
