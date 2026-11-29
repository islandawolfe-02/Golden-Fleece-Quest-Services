using Academy.Rules;

namespace Academy.Shared;

/// <summary>
/// Body of POST /internal/sessions/{id}/moves: the new state after an accepted move. ExpectedVersion is the version
/// the caller read (from its If-Match); null means the caller sent none, so no version check is made.
/// </summary>
public sealed record SaveMoveRequest(GameState State, bool FailAfterWrite, long? ExpectedVersion = null);
