using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Console;
using Microsoft.Extensions.Options;
using Xunit;

namespace Academy.Contract.Tests;

/// <summary>
/// Step 16 (criterion 5): the JSON console of every service prints the log scopes (the RequestId and the TraceId of the request),
/// and the logging adds the trace id and span id of the current request to every line. Without these two settings the ids exist in
/// memory but never reach the log that Loki and Grafana read.
/// </summary>
public class StructuredLogTests
{
    public static TheoryData<string> Services() => new()
    {
        DocumentedEndpoints.GameApi,
        DocumentedEndpoints.SessionStore,
        DocumentedEndpoints.Hint,
    };

    [Theory]
    [MemberData(nameof(Services))]
    public void Json_console_of_every_service_prints_the_log_scopes(string service)
    {
        // Arrange and Act
        var includeScopes = ServiceDocuments.ReadFromServices(service, services =>
            services.GetRequiredService<IOptionsMonitor<JsonConsoleFormatterOptions>>().CurrentValue.IncludeScopes);

        // Assert
        Assert.True(includeScopes, $"{service}: the JSON console does not print scopes, so RequestId and TraceId never reach the log");
    }

    [Theory]
    [MemberData(nameof(Services))]
    public void Every_service_adds_the_trace_id_and_span_id_to_its_log_scopes(string service)
    {
        // Arrange and Act
        var tracking = ServiceDocuments.ReadFromServices(service, services =>
            services.GetRequiredService<IOptions<LoggerFactoryOptions>>().Value.ActivityTrackingOptions);

        // Assert
        Assert.True(tracking.HasFlag(ActivityTrackingOptions.TraceId), $"{service}: the trace id is not added to the log scopes");
        Assert.True(tracking.HasFlag(ActivityTrackingOptions.SpanId), $"{service}: the span id is not added to the log scopes");
    }
}
