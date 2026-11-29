using Microsoft.Extensions.Logging;

namespace Academy.Shared;

/// <summary>
/// The log setup every service shares: one JSON object per line on stdout, with the log scopes printed. The scopes are where
/// the RequestId (our own scope, see LabHeaders) and the TraceId and SpanId (added by the framework from the current request)
/// are written, so a line can be found in Loki by its request id and followed to the other services by its trace id.
/// </summary>
public static class StructuredLogging
{
    private const string timestampFormat = "yyyy-MM-ddTHH:mm:ss.fffZ";

    /// <summary>Replaces the default log providers by the JSON console and turns on the trace id and span id of the current request.</summary>
    public static ILoggingBuilder AddStructuredConsole(this ILoggingBuilder logging)
    {
        logging.ClearProviders();
        logging.AddJsonConsole(options =>
        {
            options.UseUtcTimestamp = true;
            options.TimestampFormat = timestampFormat;
            // Without this the scopes (RequestId, TraceId) are kept in memory but never printed.
            options.IncludeScopes = true;
        });
        logging.Configure(options => options.ActivityTrackingOptions = ActivityTrackingOptions.TraceId | ActivityTrackingOptions.SpanId);
        return logging;
    }
}
