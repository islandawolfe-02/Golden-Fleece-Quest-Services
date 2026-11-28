using Academy.Rules;

namespace Academy.Shared;

/// <summary>Body of POST /internal/sessions/{id}/moves: the new state after an accepted move.</summary>
public sealed record SaveMoveRequest(GameState State, bool FailAfterWrite);
