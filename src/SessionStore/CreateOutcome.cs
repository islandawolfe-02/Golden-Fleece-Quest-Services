namespace Academy.SessionStore;

/// <summary>Why a create of a session ended the way it did. Only Created writes anything.</summary>
public enum CreateOutcome
{
    Created,

    /// <summary>A session with this id is already stored: nothing is written (the caller answers 409).</summary>
    AlreadyExists,

    /// <summary>The database write lock could not be had in time: nothing was written (the caller answers 503 STORE_UNAVAILABLE).</summary>
    Busy,
}
