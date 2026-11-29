using System.Text.Json.Serialization;
using Academy.Rules;
using Academy.Shared;

namespace Academy.Api;

// >>> P5 owned: O7, the envelope also carries the whole board (the browser draws walls and treasures from it).
// The seed a generated board came from is never part of it.
// Version (step 9) is carried for the ETag header only, so it is kept out of the JSON body.
/// <summary>
/// The session envelope returned by the API: a generated session ID, the board it uses, the authoritative state
/// and the board itself. JSON output is camelCase: { "sessionId", "boardId", "state", "board", "id" }.
/// </summary>
public sealed record Session(string SessionId, string BoardId, GameState State, Board Board, [property: JsonIgnore] long Version = 0)
{
    /// <summary>Alias required by API-CONTRACT.md (`id`); always equal to SessionId.</summary>
    [JsonPropertyName("id")]
    public string Id => SessionId;
}
// <<< P5 owned

/// <summary>Rule adapter contract used by the routes. It knows nothing about HTTP or storage.</summary>
public interface IGameRules
{
    GameState Start(Board board);
    MoveResult Apply(Board board, GameState state, MoveAction action);
}

/// <summary>Delegates to the unchanged Week 4 library and translates rule reasons to API codes.</summary>
public sealed class GameRules : IGameRules
{
    public GameState Start(Board board) => Academy.Rules.Rules.InitialState(board);

    public MoveResult Apply(Board board, GameState state, MoveAction action)
    {
        var result = Academy.Rules.Rules.EvaluateMove(board, state, action);
        // WALL and EDGE are both "a well-shaped action that is not allowed here".
        var reason = result.Reason switch
        {
            null => null,
            "WALL" or "EDGE" => "ILLEGAL_ACTION",
            "GAME_COMPLETE" => "GAME_COMPLETE",
            _ => "INVALID_REQUEST",
        };
        return result with { Reason = reason };
    }
}

// >>> P5 owned: O5, the storage contract now has a separate create, and every call carries the request id
// (the session-store adopts it as its own request id, so one request can be followed through both services).
// ErrorBody and SaveFailure moved to src/Shared.
/// <summary>Storage contract. Routes depend on this interface, never on a concrete store.</summary>
public interface ISessionStore
{
    /// <summary>The stored session, or null when the id is unknown.</summary>
    Task<Session?> LoadAsync(string id, string requestId);

    /// <summary>Stores a new session. The seed of a generated board is stored with it (never returned); null for the reference board.</summary>
    Task CreateAsync(Session session, string requestId, int? seed = null);

    /// <summary>
    /// Stores the new state of an existing session after an accepted move. A given expectedVersion that is not the stored one
    /// throws StaleVersionFailure and writes nothing. With an idempotency record the key is remembered in the same write; a key
    /// already used for another request throws IdempotencyKeyReusedFailure; a key already used for this request is a replay
    /// (nothing is written) and the result carries the stored answer.
    /// </summary>
    Task<SavedMove> SaveAsync(Session session, string requestId, bool failAfterWrite = false, long? expectedVersion = null, IdempotencyRecord? idempotency = null);

    /// <summary>The remembered Idempotency-Key, or null when it is unknown or older than 24 hours.</summary>
    Task<StoredIdempotency?> FindKeyAsync(string key, string requestId);
}

/// <summary>The result of a save: the version after the move, or (Replay set) the stored answer of the request that already ran.</summary>
public sealed record SavedMove(long Version, StoredIdempotency? Replay = null);
// <<< P5 owned
