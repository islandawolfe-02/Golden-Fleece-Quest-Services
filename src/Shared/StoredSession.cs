using Academy.Rules;

namespace Academy.Shared;

/// <summary>
/// A session as the session-store returns it: the board it is played on and the authoritative state. The seed a
/// generated board came from is stored but never part of this record. Step 9 adds the version.
/// </summary>
public sealed record StoredSession(string SessionId, string BoardId, GameState State, Board Board);
