using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Academy.Shared;

/// <summary>
/// The rate limits of the services, built on the framework limiter (no extra package). A request over a limit is answered
/// 429 TOO_MANY_REQUESTS in the one error shape, with the request id and a Retry-After header, before anything is read or
/// written, so a rejection changes nothing.
/// </summary>
public static class RateLimiting
{
    private const string rejectedMessage = "Too many requests; nothing was changed. Try again shortly.";
    private const int minimumRetryAfterSeconds = 1;

    // The probes of the platform must keep working when a service is busy, so they are never counted. Routing ignores the case of a path and a trailing slash, so the match does too.
    private static readonly string[] healthPaths = ["/health", "/healthz"];

    /// <summary>
    /// Registers one service-wide limit (a backstop against a loop with a bug, not a user limit). The rule is read from the
    /// container, so a test can replace it with a small one; the given rule is the production value.
    /// </summary>
    public static IServiceCollection AddServiceBackstopLimiter(this IServiceCollection services, RateLimitRule productionRule)
    {
        services.TryAddSingleton(productionRule);
        services.AddRateLimiter(_ => { });
        services.AddOptions<RateLimiterOptions>().Configure<RateLimitRule>((options, rule) =>
        {
            options.RejectWithTooManyRequests();
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context => PartitionFor(context, rule));
        });
        return services;
    }

    /// <summary>A rejected request becomes a 429 with the code, the request id and Retry-After.</summary>
    public static void RejectWithTooManyRequests(this RateLimiterOptions options)
    {
        options.OnRejected = async (rejected, _) =>
        {
            var context = rejected.HttpContext;
            context.Response.Headers.RetryAfter = RetryAfterSeconds(rejected.Lease).ToString(CultureInfo.InvariantCulture);
            await ErrorResponse.Create(context, StatusCodes.Status429TooManyRequests, ErrorCodes.TooManyRequests, rejectedMessage).ExecuteAsync(context);
        };
    }

    /// <summary>Adds a named policy: at most the rule's permits in each window, no queue (an extra request is refused at once).</summary>
    public static void AddFixedPolicy(this RateLimiterOptions options, string policyName, RateLimitRule rule)
    {
        options.AddFixedWindowLimiter(policyName, limiter =>
        {
            limiter.PermitLimit = rule.PermitLimit;
            limiter.Window = rule.Window;
            limiter.QueueLimit = 0;
        });
    }

    private static RateLimitPartition<string> PartitionFor(HttpContext context, RateLimitRule rule)
    {
        if (IsHealthPath(context.Request.Path))
        {
            return RateLimitPartition.GetNoLimiter("health");
        }

        return RateLimitPartition.GetFixedWindowLimiter("service", _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = rule.PermitLimit,
            Window = rule.Window,
            QueueLimit = 0,
        });
    }

    private static bool IsHealthPath(PathString path)
    {
        var text = path.Value?.TrimEnd('/');
        foreach (var healthPath in healthPaths)
        {
            if (string.Equals(text, healthPath, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    // How long the limiter says to wait, rounded up and at least one second (a Retry-After of 0 would mean "retry now").
    private static int RetryAfterSeconds(RateLimitLease lease)
    {
        if (lease.TryGetMetadata(MetadataName.RetryAfter, out var wait))
        {
            return Math.Max((int)Math.Ceiling(wait.TotalSeconds), minimumRetryAfterSeconds);
        }

        return minimumRetryAfterSeconds;
    }
}
