using Academy.Shared;

namespace Academy.SessionStore;

/// <summary>Why a save of a move ended the way it did. Only Saved writes anything.</summary>
public enum SaveMoveOutcome
{
    Saved,
    NotFound,
    StateDoesNotFitBoard,
    StaleVersion,

    /// <summary>The Idempotency-Key is already stored for this same request: nothing is written and the stored answer is returned.</summary>
    Replayed,

    /// <summary>The Idempotency-Key is already stored for another request or session: nothing is written.</summary>
    KeyReused,
}

/// <summary>
/// The outcome of SqliteStore.SaveMoveAsync. Session is set only when the outcome is Saved: the session as stored after
/// the write. Replay is set only when the outcome is Replayed: the answer stored with the key.
/// </summary>
public sealed record SaveMoveResult(SaveMoveOutcome Outcome, StoredSession? Session = null, StoredIdempotency? Replay = null);
