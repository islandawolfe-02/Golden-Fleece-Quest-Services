using Academy.Rules;

namespace Academy.Shared;

/// <summary>A session as the session-store returns it. Later steps add the board and the version.</summary>
public sealed record StoredSession(string SessionId, string BoardId, GameState State);
