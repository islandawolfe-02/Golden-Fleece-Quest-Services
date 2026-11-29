using Academy.Rules;

namespace Academy.Shared;

/// <summary>
/// A session as the session-store returns it: the board it is played on and the authoritative state. The seed a
/// generated board came from is stored but never part of this record. Version counts the accepted moves (0 for a new session); the game-api returns it as the ETag.
/// </summary>
public sealed record StoredSession(string SessionId, string BoardId, GameState State, Board Board, long Version = 0);
