namespace Academy.Shared;

/// <summary>The session-store could not be reached or did not answer in time; the error middleware maps it to 503 STORE_UNAVAILABLE.</summary>
public sealed class StoreUnavailableFailure(string message) : Exception(message)
{
}
