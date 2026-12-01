using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Academy.Api.SecureChannel;
using Academy.Rules;
using Academy.Shared;

namespace Academy.Api;

/// <summary>HTTP handlers. Routes parse bodies and choose responses; rules and storage are injected.</summary>
public static class Routes
{
    // >>> P5 owned: O7, Idempotency-Key
    private const string jsonContentType = "application/json";
    private const int acceptedStatus = 200;
    // <<< P5 owned

    public static void Map(WebApplication app)
    {
        // P5 owned: O8, each route asks for its rate limit policy; step 14a, the move endpoint also carries the ActionEndpointMarker
        // P5 owned: step 15, each route also describes itself to the OpenAPI document (name, bodies, answers); behaviour is unchanged
        app.MapGet("/api/boards/{id}", GetBoard).RequireRateLimiting(RatePolicies.Reads)
            .WithName("GetBoard").RequireSecureChannel().Produces<Board>(200).ProducesErrors(400, 401, 404, 429);
        app.MapPost("/api/sessions", Create).RequireRateLimiting(RatePolicies.Starts)
            .WithName("StartGame").RequireSecureChannel().AcceptsBody<StartGameBody>().Produces<Session>(201).ProducesErrors(400, 401, 404, 413, 429, 500, 503);
        app.MapGet("/api/sessions/{id}", Get).RequireRateLimiting(RatePolicies.Reads)
            .WithName("GetSession").RequireSecureChannel().Produces<Session>(200).ProducesErrors(400, 401, 404, 429, 500, 503);
        app.MapPost("/api/sessions/{id}/actions", Act).RequireRateLimiting(RatePolicies.Moves).WithMetadata(ActionEndpointMarker.Instance)
            .WithName("MakeMove").RequireSecureChannel().AcceptsBody<MoveBody>().Produces<Session>(200).ProducesErrors(400, 401, 404, 409, 412, 413, 422, 429, 500, 503);
        app.MapPost("/api/sessions/{id}/hint", Hint).RequireRateLimiting(RatePolicies.Hints)
            .WithName("GetHint").RequireSecureChannel().Produces<JsonObject>(200).ProducesErrors(400, 401, 404, 413, 429, 500, 503);
        // P5 owned: ADR 0019, the one plain route of the secure channel; the five routes above require it
        app.MapPost("/api/secure/handshake", SecureHandshake.Handle).RequireRateLimiting(RatePolicies.Handshakes)
            .WithName("SecureHandshake").AcceptsBody<HandshakeBody>().Produces<HandshakeReply>(200).ProducesErrors(400, 413, 429);
    }

    public static IResult GetBoard(string id, HttpContext context) =>
        id == ReferenceBoard.Id
            ? Results.Json(ReferenceBoard.Value, JsonOptions.Web)
            : Error(context, 404, "NOT_FOUND", "Board not found");

    /// <summary>POST /api/sessions { "boardId": "reference" | "random-7x7" } -> 201 + Location + envelope.</summary>
    public static async Task<IResult> Create(HttpContext context, StartGameService games, ISessionStore store)
    {
        // Supplied board validation.
        var body = await RequestParser.ReadObjectAsync(context);
        if (body is null) return Error(context, 400, "INVALID_REQUEST", "Body must be a JSON object.");
        if (!RequestParser.TryGetString(body.Value, "boardId", out var boardId))
            return Error(context, 400, "INVALID_REQUEST", "boardId must be a string.");

        // >>> P5 owned: O7, the use case makes the session for either board; an unknown id stores nothing
        var started = games.Start(boardId, context.TraceIdentifier);
        if (started is null) return Error(context, 404, "NOT_FOUND", "Board not found");
        // <<< P5 owned

        // >>> P5 owned: O7, the seed is stored with the session but only the session itself is returned
        await store.CreateAsync(started.Session, context.TraceIdentifier, started.Seed);
        context.Response.Headers.ETag = VersionTag.Format(started.Session.Version);
        // <<< P5 owned
        return Results.Created($"/api/sessions/{started.Session.SessionId}", started.Session);
    }

    /// <summary>GET /api/sessions/{id} -> 200 envelope or 404 NOT_FOUND.</summary>
    public static async Task<IResult> Get(string id, HttpContext context, ISessionStore store)
    {
        var session = await store.LoadAsync(id, context.TraceIdentifier);
        if (session is null) return Error(context, 404, "NOT_FOUND", "Session not found");

        // >>> P5 owned: O7, the version goes out as the ETag (ADR-0007)
        context.Response.Headers.ETag = VersionTag.Format(session.Version);
        // <<< P5 owned
        return Results.Ok(session);
    }

    /// <summary>POST /api/sessions/{id}/actions { "type": "move", "direction": "east" }.</summary>
    public static async Task<IResult> Act(
        string id, HttpContext context, IGameRules rules, ISessionStore store, TrainingFailures failures, ILoggerFactory loggers)
    {
        // Supplied input-shape validation: string type "move" and a known direction.
        var body = await RequestParser.ReadObjectAsync(context);
        if (body is null
            || !RequestParser.TryGetString(body.Value, "type", out var type) || type != "move"
            || !RequestParser.TryGetString(body.Value, "direction", out var direction)
            || !Academy.Rules.Rules.Directions.ContainsKey(direction))
        {
            return Error(context, 400, "INVALID_REQUEST", "Expected { \"type\": \"move\", \"direction\": \"north|east|south|west\" }.");
        }

        // >>> P5 owned: O7, If-Match (ADR-0007): a malformed value is refused before anything is read or written
        var ifMatch = VersionTag.ParseIfMatch(context.Request.Headers.TryGetValue("If-Match", out var ifMatchValues) ? ifMatchValues.ToString() : null);
        if (ifMatch.Kind == IfMatchKind.Malformed)
            return Error(context, 400, "INVALID_REQUEST", "If-Match must be * or one quoted version number such as \"3\".");
        // <<< P5 owned

        // >>> P5 owned: O7, Idempotency-Key (ADR-0007). The key is checked and looked up BEFORE the session is loaded, the version
        // is compared and the rules run, because a repeated request is answered with the answer it already got: a replay of an
        // accepted move stays 200 although the version has moved on, and a replay of a winning move is not GAME_COMPLETE.
        // Everything here only reads, so a rejection writes nothing.
        if (!TryReadIdempotencyKey(context, out var key))
            return Error(context, 400, "INVALID_REQUEST", "Idempotency-Key must be 1 to 64 letters, digits, dots, underscores or dashes.");
        var bodyHash = IdempotencyRules.HashBody(IdempotencyRules.CanonicalBody(type, direction));
        if (key is not null)
        {
            var known = await store.FindKeyAsync(key, context.TraceIdentifier);
            if (known is not null)
            {
                if (known.SessionId != id || known.BodyHash != bodyHash)
                    return Error(context, 422, ErrorCodes.IdempotencyKeyReused, "This Idempotency-Key was already used for a different request; nothing was changed.");
                return Replay(context, known);
            }
        }
        // <<< P5 owned

        // Supplied load of the authoritative session.
        var session = await store.LoadAsync(id, context.TraceIdentifier);
        if (session is null) return Error(context, 404, "NOT_FOUND", "Session not found");

        // >>> P5 owned: O7, a version that is not the stored one is stale: refused before the rules run, nothing is written.
        // The order of the checks is: body shape 400, If-Match format 400, session 404, version 412, rules 409, save.
        // So a stale If-Match on a finished game is 412, not GAME_COMPLETE (tested in MoveCheckOrderTests).
        if (ifMatch.Kind == IfMatchKind.Version && ifMatch.Version != session.Version)
            return Error(context, 412, ErrorCodes.StaleVersion, "The session changed since you loaded it; reload it and try again. Nothing was changed.");
        // <<< P5 owned

        // Supplied training-failure flag (TRAINING_FAILURES=1 and X-Training-Failure: after-write).
        var failAfterWrite = failures.Requested(context);

        // P5 owned: O7, the move is checked against the stored board, not the reference board
        var result = rules.Apply(session.Board, session.State, new MoveAction(type, direction));

        // >>> P5 owned: step 21 (owner decision D6), on a generated board a rock or an edge wrecks the voyage: lost, nothing else changes
        if (VoyageRules.IsCrash(session.Board, result))
        {
            var reason = VoyageRules.ReasonFor(session.Board, session.State, direction);
            loggers.CreateLogger("Academy.Api.Voyage").LogWarning(
                "Voyage wrecked on {BoardId}: reason {Reason}, session {SessionId}, request {RequestId}", session.Board.Id, reason, id, context.TraceIdentifier);
            result = new MoveResult(true, null, VoyageRules.Wreck(session.State));
        }
        // <<< P5 owned

        if (!result.Accepted) return Error(context, 409, result.Reason!, "Move rejected; confirmed state is unchanged.");

        var updated = session with { State = result.State };
        // >>> P5 owned: O7, the save always names the version THIS request loaded, even when the client sent no If-Match
        // (or "*"; those only skip the comparison with the client's tag). So a second writer that loaded the same
        // version gets 412 instead of silently overwriting the first (a lost update). The store returns the new version.
        // With a key, the answer is turned into text first: the same text is stored with the key and sent now, so a replay is
        // byte for byte the same.
        string? answerText = null;
        IdempotencyRecord? record = null;
        if (key is not null)
        {
            answerText = JsonSerializer.Serialize(updated, JsonOptions.Web);
            record = new IdempotencyRecord(key, bodyHash, acceptedStatus, answerText);
        }

        var saved = await store.SaveAsync(updated, context.TraceIdentifier, failAfterWrite, session.Version, record);
        if (saved.Replay is not null)
            return Replay(context, saved.Replay); // a second request with this key won the race to the store
        context.Response.Headers.ETag = VersionTag.Format(saved.Version);
        // <<< P5 owned
        if (answerText is not null) return Results.Text(answerText, jsonContentType, Encoding.UTF8, acceptedStatus);
        return Results.Ok(updated with { Version = saved.Version });
    }

    // >>> P5 owned: O7, Idempotency-Key helpers
    // False when the header is there but is not 1 to 64 safe characters. A missing header is fine: the key is then null.
    private static bool TryReadIdempotencyKey(HttpContext context, out string? key)
    {
        key = null;
        if (!context.Request.Headers.TryGetValue(IdempotencyRules.KeyHeader, out var values)) return true;
        var value = values.ToString();
        if (!IdempotencyRules.IsValidKey(value)) return false;
        key = value;
        return true;
    }

    // The stored answer of a request that already ran: same status, same bytes, the ETag of that answer, and a marker header.
    private static IResult Replay(HttpContext context, StoredIdempotency known)
    {
        context.Response.Headers[IdempotencyRules.ReplayedHeader] = "true";
        context.Response.Headers.ETag = VersionTag.Format(known.ResultVersion);
        return Results.Text(known.ResponseBody, jsonContentType, Encoding.UTF8, known.ResponseStatus);
    }
    // <<< P5 owned

    /// <summary>
    /// POST /api/sessions/{id}/hint: loads the authoritative session and forwards only that board and
    /// state to the Week 3 hint server. Any client-supplied state in the body is ignored. Advice never
    /// applies an action, so nothing is saved here.
    /// </summary>
    public static async Task<IResult> Hint(string id, HttpContext context, ISessionStore store, HintClient hints)
    {
        var session = await store.LoadAsync(id, context.TraceIdentifier);
        if (session is null) return Error(context, 404, "NOT_FOUND", "Session not found");

        // P5 owned: O7, the stored board's budget
        var stateVersion = session.Board.InitialMoves - session.State.MovesRemaining;
        var reply = await hints.AskAsync(session.Board, session.State, stateVersion, context.TraceIdentifier);
        if (reply is null)
            return Error(context, 503, "HINT_UNAVAILABLE", "The hint service is unavailable; game state is unchanged.");

        reply["requestId"] = context.TraceIdentifier;
        // P5 owned: step 16, the number of moves the advice was computed for, so the browser can tell when it is one move behind
        reply["stateVersion"] = stateVersion;
        return Results.Json(reply);
    }

    /// <summary>Every error carries code, message and the request's correlation ID.</summary>
    // >>> P5 owned: O5, the one error shape now comes from src/Shared (ErrorBody moved there)
    public static IResult Error(HttpContext context, int status, string code, string message) =>
        ErrorResponse.Create(context, status, code, message);
    // <<< P5 owned
}

/// <summary>Supplied parser: reads a JSON object body and checks field kinds.</summary>
public static class RequestParser
{
    public static async Task<JsonElement?> ReadObjectAsync(HttpContext context)
    {
        try
        {
            using var doc = await JsonDocument.ParseAsync(context.Request.Body);
            return doc.RootElement.ValueKind == JsonValueKind.Object ? doc.RootElement.Clone() : null;
        }
        catch (JsonException)
        {
            return null; // broken JSON (for example a lone "{") is a 400, not a 500
        }
    }

    public static bool TryGetString(JsonElement body, string name, out string value)
    {
        value = "";
        if (!body.TryGetProperty(name, out var prop) || prop.ValueKind != JsonValueKind.String) return false;
        value = prop.GetString()!;
        return true;
    }
}
