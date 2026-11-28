using Microsoft.AspNetCore.Http;

namespace Academy.Shared;

/// <summary>Builds the one error shape every service returns.</summary>
public static class ErrorResponse
{
    /// <summary>Every error carries code, message and the request's correlation ID.</summary>
    public static IResult Create(HttpContext context, int status, string code, string message)
    {
        return Results.Json(new ErrorBody(code, message, context.TraceIdentifier), JsonOptions.Web, statusCode: status);
    }
}
