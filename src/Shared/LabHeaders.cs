using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Academy.Shared;

/// <summary>The request-id and lab headers every service sends (moved from the supplied Plumbing.cs).</summary>
public static partial class LabHeaders
{
    private const int generatedIdLength = 12;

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
    /// HttpContext.TraceIdentifier and echo it with the public lab headers.
    /// </summary>
    public static IApplicationBuilder UseLabHeaders(this IApplicationBuilder app, string release, string environment)
    {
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
            await next(context);
        });
    }
}
