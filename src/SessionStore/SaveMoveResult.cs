using Academy.Shared;

namespace Academy.SessionStore;

/// <summary>Why a save of a move ended the way it did. Only Saved writes anything.</summary>
public enum SaveMoveOutcome
{
    Saved,
    NotFound,
    StateDoesNotFitBoard,
    StaleVersion,
}

/// <summary>The outcome of SqliteStore.SaveMoveAsync. Session is set only when the outcome is Saved: the session as stored after the write.</summary>
public sealed record SaveMoveResult(SaveMoveOutcome Outcome, StoredSession? Session = null);
