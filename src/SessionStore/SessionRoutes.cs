using System.Text.Json;
using Academy.Boards;
using Academy.Rules;
using Academy.Shared;

namespace Academy.SessionStore;

/// <summary>
/// The internal session routes (plan 3.3, rows 1 to 3, without version or key logic yet). The paths start with
/// /internal/ so a mistake in the edge proxy rule can never expose them.
/// </summary>
public static class SessionRoutes
{
    // The statuses the rules produce (src/Rules/Rules.cs): playing, won (on the exit with every treasure) and lost
    // (no moves left). Anything else is not a game state.
    // shortcut: these names are copied from src/Rules/Rules.cs (a supplied, unchanged file); share them when Rules is next changed.
    // The numeric bounds on position, movesRemaining and score are checked against the stored board (BoardChecks).
    private static readonly string[] knownStatuses = ["playing", "won", "lost"];

    public static void Map(WebApplication app)
    {
        // Step 15: each route also describes itself to the OpenAPI document (name, body, answers); behaviour is unchanged.
        app.MapPost("/internal/sessions", Create)
            .WithName("CreateSession").AcceptsBody<CreateSessionRequest>().Produces<StoredSession>(201).ProducesErrors(400, 409, 413, 429, 500, 503);
        app.MapGet("/internal/sessions/{id}", Get)
            .WithName("GetSession").Produces<StoredSession>(200).ProducesErrors(400, 404, 429, 500);
        app.MapPost("/internal/sessions/{id}/moves", SaveMove)
            .WithName("SaveMove").AcceptsBody<SaveMoveRequest>().Produces<StoredSession>(200).ProducesErrors(400, 404, 412, 413, 422, 429, 500, 503);
        app.MapGet("/internal/idempotency/{key}", GetKey)
            .WithName("GetIdempotencyKey").Produces<StoredIdempotency>(200).ProducesErrors(400, 404, 429);
    }

    /// <summary>POST /internal/sessions: 201 + Location + the stored session, 400 bad shape, 409 id exists, 503 database busy (nothing was changed).</summary>
    public static async Task<IResult> Create(HttpContext context, SqliteStore store, TrainingFailures failures)
    {
        var request = await ReadBodyAsync<CreateSessionRequest>(context);
        if (request is null
            || !IsValidId(request.SessionId)
            || !IsValidId(request.BoardId)
            || !IsValidState(request.State)
            || !BoardChecks.IsWellFormed(request.Board)
            || request.Board.Id != request.BoardId
            || !BoardChecks.StateFitsBoard(request.Board, request.State))
        {
            return ErrorResponse.Create(context, 400, ErrorCodes.InvalidRequest, "Expected { sessionId, boardId, state, board, failAfterWrite } with a state that fits the board.");
        }

        // Defence in depth (step 6b): the store does not trust its caller, so an unwinnable or overlapping board is
        // refused here too. The validator needs the well-formed board checked above.
        var boardProblems = BoardValidator.Check(request.Board);
        if (boardProblems.Count > 0)
        {
            return ErrorResponse.Create(context, 400, ErrorCodes.InvalidRequest, "The board breaks the board rules: " + string.Join(", ", boardProblems) + ".");
        }

        var session = new StoredSession(request.SessionId, request.BoardId, request.State, request.Board);
        var created = await store.CreateAsync(session, request.Seed, request.FailAfterWrite && failures.Enabled);
        if (created == CreateOutcome.Busy)
        {
            return ErrorResponse.Create(context, 503, ErrorCodes.StoreUnavailable, StoreBusyAnswer.Message);
        }

        if (created == CreateOutcome.AlreadyExists)
        {
            return ErrorResponse.Create(context, 409, ErrorCodes.SessionExists, "A session with this id already exists.");
        }

        return Results.Created($"/internal/sessions/{session.SessionId}", session);
    }

    /// <summary>GET /internal/sessions/{id}: 200 the stored session or 404 NOT_FOUND.</summary>
    public static async Task<IResult> Get(string id, HttpContext context, SqliteStore store)
    {
        if (!IsValidId(id))
        {
            return BadId(context);
        }

        var session = await store.LoadAsync(id);
        if (session is null)
        {
            return NotFound(context);
        }

        return Results.Json(session, JsonOptions.Web);
    }

    /// <summary>POST /internal/sessions/{id}/moves: saves the new state. 200, 400 bad shape, 404 unknown session, 412 stale version, 503 database busy (nothing was changed).</summary>
    public static async Task<IResult> SaveMove(string id, HttpContext context, SqliteStore store, TrainingFailures failures)
    {
        if (!IsValidId(id))
        {
            return BadId(context);
        }

        var request = await ReadBodyAsync<SaveMoveRequest>(context);
        if (request is null || !IsValidState(request.State) || request.ExpectedVersion < 0
            || (request.Idempotency is not null && !IdempotencyRules.IsValidRecord(request.Idempotency)))
        {
            return ErrorResponse.Create(context, 400, ErrorCodes.InvalidRequest, "Expected { state, failAfterWrite, expectedVersion (optional, not negative), idempotency (optional: key, bodyHash, responseStatus, responseBody) }.");
        }

        // The session lookup, the board check, the version check and the write all happen in one transaction in the store.
        var result = await store.SaveMoveAsync(id, request.State, request.ExpectedVersion, request.FailAfterWrite && failures.Enabled, request.Idempotency);
        switch (result.Outcome)
        {
            case SaveMoveOutcome.NotFound:
                return NotFound(context);
            case SaveMoveOutcome.StateDoesNotFitBoard:
                return ErrorResponse.Create(context, 400, ErrorCodes.InvalidRequest, "The state does not fit the board of this session.");
            case SaveMoveOutcome.StaleVersion:
                return ErrorResponse.Create(context, 412, ErrorCodes.StaleVersion, "The stored version is not the expected version; nothing was changed.");
            case SaveMoveOutcome.Busy:
                return ErrorResponse.Create(context, 503, ErrorCodes.StoreUnavailable, StoreBusyAnswer.Message);
            case SaveMoveOutcome.KeyReused:
                return ErrorResponse.Create(context, 422, ErrorCodes.IdempotencyKeyReused, "The key was already used for a different request or session; nothing was changed.");
            case SaveMoveOutcome.Replayed:
                context.Response.Headers[IdempotencyRules.ReplayedHeader] = "true";
                return Results.Json(result.Replay, JsonOptions.Web);
            default:
                return Results.Json(result.Session, JsonOptions.Web);
        }
    }

    /// <summary>GET /internal/idempotency/{key}: 200 the remembered key, or 404 NOT_FOUND (also when it is older than 24 hours).</summary>
    public static async Task<IResult> GetKey(string key, HttpContext context, SqliteStore store)
    {
        if (!IdempotencyRules.IsValidKey(key))
        {
            return ErrorResponse.Create(context, 400, ErrorCodes.InvalidRequest, "The key in the path is not valid.");
        }

        var known = await store.FindKeyAsync(key);
        if (known is null)
        {
            return ErrorResponse.Create(context, 404, ErrorCodes.NotFound, "Key not found");
        }

        return Results.Json(known, JsonOptions.Web);
    }

    private static IResult BadId(HttpContext context)
    {
        return ErrorResponse.Create(context, 400, ErrorCodes.InvalidRequest, "The session id in the path is not valid.");
    }

    private static IResult NotFound(HttpContext context)
    {
        return ErrorResponse.Create(context, 404, ErrorCodes.NotFound, "Session not found");
    }

    // Reads the JSON body. A body that is not JSON, or is not sent as JSON, is a 400, not a 500, so it returns null
    // (the caller rejects it).
    private static async Task<T?> ReadBodyAsync<T>(HttpContext context) where T : class
    {
        if (!context.Request.HasJsonContentType())
        {
            return null;
        }

        try
        {
            return await context.Request.ReadFromJsonAsync<T>(JsonOptions.Web);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // The ids come from another service, but they are still checked: the same safe-character rule as the request id.
    private static bool IsValidId(string? id)
    {
        return id is not null && LabHeaders.IsSafeId(id);
    }

    // JSON deserialisation does not enforce non-null fields, so every field the store will use is checked here.
    private static bool IsValidState(GameState? state)
    {
        if (state is null || state.Position is null || state.Collected is null)
        {
            return false;
        }

        if (!knownStatuses.Contains(state.Status))
        {
            return false;
        }

        foreach (var treasureId in state.Collected)
        {
            if (string.IsNullOrWhiteSpace(treasureId))
            {
                return false;
            }
        }

        return true;
    }
}
