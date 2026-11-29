using Academy.Rules;

namespace Academy.Shared;

/// <summary>
/// Body of POST /internal/hint: the board and state game-api loaded from its stored session (never from the browser),
/// and the version of the state (InitialMoves minus MovesRemaining, as in the supplied model body).
/// </summary>
public sealed record HintRequest(Board Board, GameState State, int StateVersion);
