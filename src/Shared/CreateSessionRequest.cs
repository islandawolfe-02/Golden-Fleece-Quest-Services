using Academy.Rules;

namespace Academy.Shared;

/// <summary>Body of POST /internal/sessions. FailAfterWrite asks for the teaching failure (needs the store's own switch).</summary>
public sealed record CreateSessionRequest(string SessionId, string BoardId, GameState State, Board Board, bool FailAfterWrite);
