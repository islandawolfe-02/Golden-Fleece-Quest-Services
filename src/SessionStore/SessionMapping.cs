using System.Text.Json;
using Academy.Api;
using Academy.Boards;
using Academy.Rules;
using Academy.Shared;

namespace Academy.SessionStore;

/// <summary>Converts between the wire record and the stored row.</summary>
public static class SessionMapping
{
    public static SessionRow ToRow(StoredSession session, long? seed)
    {
        return new SessionRow
        {
            SessionId = session.SessionId,
            BoardId = session.BoardId,
            StateJson = StateToJson(session.State),
            BoardJson = JsonSerializer.Serialize(session.Board, JsonOptions.Web),
            Seed = seed,
        };
    }

    public static StoredSession FromRow(SessionRow row)
    {
        var state = JsonSerializer.Deserialize<GameState>(row.StateJson, JsonOptions.Web);
        if (state is null)
        {
            throw new InvalidOperationException($"Session {row.SessionId} has empty state.");
        }

        return new StoredSession(row.SessionId, row.BoardId, state, ReadBoard(row), row.Version);
    }

    public static string StateToJson(GameState state)
    {
        return JsonSerializer.Serialize(state, JsonOptions.Web);
    }

    // A row written before M2 has no stored board (BoardJson is null). It was always the reference board, so that
    // is the only id accepted without one; any other id with no board means the data is damaged, which is an error.
    private static Board ReadBoard(SessionRow row)
    {
        if (row.BoardJson is null)
        {
            if (row.BoardId == ReferenceBoard.Id)
            {
                return ReferenceBoard.Value;
            }

            throw new InvalidOperationException($"Session {row.SessionId} has no stored board and board '{row.BoardId}' is not the reference board.");
        }

        var board = JsonSerializer.Deserialize<Board>(row.BoardJson, JsonOptions.Web);
        if (board is null)
        {
            throw new InvalidOperationException($"Session {row.SessionId} has an empty stored board.");
        }

        // Damaged data (for example "{}") would deserialize with null members, so apply the same check as the create path.
        if (!BoardChecks.IsWellFormed(board))
        {
            throw new InvalidOperationException($"Session {row.SessionId} has a stored board with missing or invalid parts.");
        }

        return board;
    }
}
