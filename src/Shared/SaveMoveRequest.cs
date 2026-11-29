using Academy.Rules;

namespace Academy.Shared;

/// <summary>
/// Body of POST /internal/sessions/{id}/moves: the new state after an accepted move. ExpectedVersion is the version
/// the caller read (from its If-Match); the game-api always sends the version it loaded. Idempotency, when given,
/// is remembered in the same transaction as the move, or replayed if the key is already known.
/// </summary>
public sealed record SaveMoveRequest(GameState State, bool FailAfterWrite, long? ExpectedVersion = null, IdempotencyRecord? Idempotency = null);
