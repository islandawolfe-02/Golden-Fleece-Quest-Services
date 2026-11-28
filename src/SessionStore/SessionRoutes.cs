using System.Text.Json;
using Academy.Rules;
using Academy.Shared;

namespace Academy.SessionStore;

/// <summary>
/// The internal session routes (plan 3.3, rows 1 to 3, without version or key logic yet). The paths start with
/// /internal/ so a mistake in the edge proxy rule can never expose them.
/// </summary>
public static class SessionRoutes
{
    public static void Map(WebApplication app)
    {
        app.MapPost("/internal/sessions", Create);
        app.MapGet("/internal/sessions/{id}", Get);
        app.MapPost("/internal/sessions/{id}/moves", SaveMove);
    }

    /// <summary>POST /internal/sessions: 201 + Location + the stored session, 400 bad shape, 409 id exists.</summary>
    public static async Task<IResult> Create(HttpContext context, SqliteStore store, TrainingFailures failures)
    {
        var request = await ReadBodyAsync<CreateSessionRequest>(context);
        if (request is null
            || string.IsNullOrWhiteSpace(request.SessionId)
            || string.IsNullOrWhiteSpace(request.BoardId)
            || !IsValidState(request.State))
        {
            return ErrorResponse.Create(context, 400, ErrorCodes.InvalidRequest, "Expected { sessionId, boardId, state, failAfterWrite }.");
        }

        var session = new StoredSession(request.SessionId, request.BoardId, request.State);
        var created = await store.CreateAsync(session, request.FailAfterWrite && failures.Enabled);
        if (!created)
        {
            return ErrorResponse.Create(context, 409, ErrorCodes.SessionExists, "A session with this id already exists.");
        }

        return Results.Created($"/internal/sessions/{session.SessionId}", session);
    }

    /// <summary>GET /internal/sessions/{id}: 200 the stored session or 404 NOT_FOUND.</summary>
    public static async Task<IResult> Get(string id, HttpContext context, SqliteStore store)
    {
        var session = await store.LoadAsync(id);
        if (session is null)
        {
            return NotFound(context);
        }

        return Results.Json(session, JsonOptions.Web);
    }

    /// <summary>POST /internal/sessions/{id}/moves: saves the new state. 200, 400 bad shape, 404 unknown session.</summary>
    public static async Task<IResult> SaveMove(string id, HttpContext context, SqliteStore store, TrainingFailures failures)
    {
        var request = await ReadBodyAsync<SaveMoveRequest>(context);
        if (request is null || !IsValidState(request.State))
        {
            return ErrorResponse.Create(context, 400, ErrorCodes.InvalidRequest, "Expected { state, failAfterWrite }.");
        }

        var saved = await store.SaveMoveAsync(id, request.State, request.FailAfterWrite && failures.Enabled);
        if (!saved)
        {
            return NotFound(context);
        }

        var session = await store.LoadAsync(id);
        return Results.Json(session, JsonOptions.Web);
    }

    private static IResult NotFound(HttpContext context)
    {
        return ErrorResponse.Create(context, 404, ErrorCodes.NotFound, "Session not found");
    }

    // Reads the JSON body. Broken JSON is a 400, not a 500, so it returns null (the caller rejects it).
    private static async Task<T?> ReadBodyAsync<T>(HttpContext context) where T : class
    {
        try
        {
            return await context.Request.ReadFromJsonAsync<T>(JsonOptions.Web);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // JSON deserialisation does not enforce non-null fields, so every field the store will use is checked here.
    private static bool IsValidState(GameState? state)
    {
        return state is not null
            && state.Position is not null
            && state.Collected is not null
            && !string.IsNullOrWhiteSpace(state.Status);
    }
}
