using Academy.Rules;

namespace Academy.Shared;

/// <summary>
/// Body of POST /internal/sessions. FailAfterWrite asks for the teaching failure (needs the store's own switch).
/// Seed is the seed a generated board came from (null for the reference board). It travels this way only: the store
/// writes it and never returns it.
/// </summary>
public sealed record CreateSessionRequest(string SessionId, string BoardId, GameState State, Board Board, bool FailAfterWrite, long? Seed = null);
