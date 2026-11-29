namespace Academy.Shared;

/// <summary>
/// The session-store's own "the database is busy" answer: 503 STORE_UNAVAILABLE that says nothing was changed. It is sent
/// by the store (so it is alive and reachable) and read by game-api, which must not count it as an outage. One class holds
/// the text and the test for it, so the two sides cannot drift apart.
/// </summary>
public static class StoreBusyAnswer
{
    /// <summary>The message the store sends.</summary>
    public const string Message = "The database is busy; nothing was changed. Try again shortly.";

    // The part game-api looks for: a 503 from a proxy or a crashing store never says this.
    private const string nothingChangedPhrase = "nothing was changed";

    /// <summary>True when the error body is the store's busy answer (the code and the phrase), false for any other 503.</summary>
    public static bool Matches(ErrorBody? body)
    {
        return body is not null
            && body.Code == ErrorCodes.StoreUnavailable
            && body.Message is not null
            && body.Message.Contains(nothingChangedPhrase, StringComparison.Ordinal);
    }
}
