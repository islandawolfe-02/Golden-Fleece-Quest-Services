namespace Academy.Shared;

/// <summary>The session changed since the caller read it (the If-Match version no longer matches); the error middleware maps it to 412 STALE_VERSION.</summary>
public sealed class StaleVersionFailure() : Exception("The session version no longer matches.");
