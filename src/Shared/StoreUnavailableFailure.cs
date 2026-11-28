namespace Academy.Shared;

/// <summary>
/// The session-store could not be reached or did not answer in time; the error middleware maps it to 503 STORE_UNAVAILABLE.
/// ResultUnknown is true after a write that timed out: the store may already have committed the write, so the message must not say
/// "nothing was changed". It is true for any failure of a write after the connection was made (a reset too). It is false for a refused connection, where the request never reached the store, and for every read.
/// </summary>
public sealed class StoreUnavailableFailure(string message, bool resultUnknown = false) : Exception(message)
{
    public bool ResultUnknown { get; } = resultUnknown;
}
