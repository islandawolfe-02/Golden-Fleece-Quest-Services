using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Academy.Shared;

/// <summary>
/// Helpers that describe a route to the OpenAPI document (ADR 0006). They only add metadata: a route behaves exactly as it
/// did without them. The error body is declared here once, so no route repeats it.
/// </summary>
public static class OpenApiMetadata
{
    // Why "*/*" and not "application/json": a route that declares a content type is matched on it by the framework, so a body
    // sent as text/plain would get a bare 415 before our code runs. Our routes answer that case themselves with 400
    // INVALID_REQUEST in the one error shape (with the request id), and the tests require it. "*/*" documents the body without
    // changing that behaviour.
    private const string anyContentType = "*/*";

    /// <summary>Documents the JSON body of a route as type T (the route reads and checks the body itself).</summary>
    public static RouteHandlerBuilder AcceptsBody<T>(this RouteHandlerBuilder route)
        where T : notnull
    {
        return route.Accepts<T>(anyContentType);
    }

    /// <summary>Declares that the route can answer each of these status codes with the one error body (code, message, request id).</summary>
    public static RouteHandlerBuilder ProducesErrors(this RouteHandlerBuilder route, params int[] statusCodes)
    {
        foreach (var statusCode in statusCodes)
        {
            route.Produces<ErrorBody>(statusCode);
        }

        return route;
    }
}
