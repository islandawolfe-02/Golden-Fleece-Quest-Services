using System.Text.Json;
using Academy.Api;
using Academy.Rules;
using Academy.Shared;

namespace Academy.SessionStore;

/// <summary>Converts between the wire record and the stored row.</summary>
public static class SessionMapping
{
    public static SessionRow ToRow(StoredSession session)
    {
        return new SessionRow
        {
            SessionId = session.SessionId,
            BoardId = session.BoardId,
            StateJson = StateToJson(session.State),
        };
    }

    public static StoredSession FromRow(SessionRow row)
    {
        var state = JsonSerializer.Deserialize<GameState>(row.StateJson, JsonOptions.Web);
        if (state is null)
        {
            throw new InvalidOperationException($"Session {row.SessionId} has empty state.");
        }

        return new StoredSession(row.SessionId, row.BoardId, state);
    }

    public static string StateToJson(GameState state)
    {
        return JsonSerializer.Serialize(state, JsonOptions.Web);
    }
}
