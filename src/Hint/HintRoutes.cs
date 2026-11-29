using System.Text.Json;
using Academy.Shared;

namespace Academy.Hint;

/// <summary>The internal hint route (plan 3.4). The path starts with /internal/ so the edge proxy can never expose it.</summary>
public static class HintRoutes
{
    public static void Map(WebApplication app)
    {
        // Step 15: the route also describes itself to the OpenAPI document (name, body, answers); behaviour is unchanged.
        app.MapPost("/internal/hint", Advise)
            .WithName("Advise").AcceptsBody<HintRequest>().Produces<HintReply>(200).ProducesErrors(400, 413, 429, 500);
    }

    /// <summary>POST /internal/hint: 200 the advice, or 400 INVALID_REQUEST. Changes nothing and reads no storage.</summary>
    public static async Task<IResult> Advise(HttpContext context, HintAdvisor advisor)
    {
        var request = await ReadBodyAsync(context);
        if (request is null || !HintRequestChecks.IsValid(request))
        {
            return ErrorResponse.Create(context, 400, ErrorCodes.InvalidRequest, "Expected { board, state, stateVersion } with a complete board and state.");
        }

        var reply = await advisor.AdviseAsync(request.Board, request.State, request.StateVersion, context.TraceIdentifier);
        return Results.Json(reply, JsonOptions.Web);
    }

    // A body that is not JSON, or is not sent as JSON, is a 400, not a 500, so it returns null (the caller rejects it).
    private static async Task<HintRequest?> ReadBodyAsync(HttpContext context)
    {
        if (!context.Request.HasJsonContentType())
        {
            return null;
        }

        try
        {
            return await context.Request.ReadFromJsonAsync<HintRequest>(JsonOptions.Web);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
