using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Academy.Shared;

/// <summary>The request-id and lab headers every service sends (moved from the supplied Plumbing.cs).</summary>
public static partial class LabHeaders
{
    private const int generatedIdLength = 12;

    // The category of the logger that opens the scope, and the name the JSON console prints for the id.
    private const string requestScopeCategory = "Academy.Shared.RequestScope";
    private const string requestIdScopeName = "RequestId";

    // Letters, digits, dot, underscore and dash, at most 64: a client value outside this is never trusted or logged.
    // The end anchor is \z, not $: in .NET, $ also matches before a final newline, so "abc\n" would pass.
    [GeneratedRegex("^[A-Za-z0-9._-]{1,64}\\z")]
    private static partial Regex SafeId();

    /// <summary>True when the value is 1 to 64 letters, digits, dots, underscores or dashes (also used for session and board ids).</summary>
    public static bool IsSafeId(string value)
    {
        return SafeId().IsMatch(value);
    }

    /// <summary>
    /// Correlation: reuse a safe incoming X-Request-Id or generate one, store it in
    /// HttpContext.TraceIdentifier and echo it with the public lab headers. Also opens a log scope with that id around the
    /// rest of the request, so every log line written while the request runs carries it (the web server's own RequestId in its
    /// scope is a different, generated number; this one is the id the client and the other services see).
    /// </summary>
    public static IApplicationBuilder UseLabHeaders(this IApplicationBuilder app, string release, string environment)
    {
        var scopeLogger = app.ApplicationServices.GetRequiredService<ILoggerFactory>().CreateLogger(requestScopeCategory);
        return app.Use(async (context, next) =>
        {
            var incoming = context.Request.Headers["X-Request-Id"].ToString();
            if (SafeId().IsMatch(incoming))
            {
                context.TraceIdentifier = incoming;
            }
            else
            {
                context.TraceIdentifier = "req-" + Guid.NewGuid().ToString("N")[..generatedIdLength];
            }

            context.Response.OnStarting(() =>
            {
                context.Response.Headers["X-Request-Id"] = context.TraceIdentifier;
                context.Response.Headers["X-Lab-Release"] = release;
                context.Response.Headers["X-Lab-Environment"] = environment;
                return Task.CompletedTask;
            });
            using (scopeLogger.BeginScope(new Dictionary<string, object> { [requestIdScopeName] = context.TraceIdentifier }))
            {
                await next(context);
            }
        });
    }
}
