using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Academy.Shared;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;
using static Academy.Api.Tests.GameCalls;

namespace Academy.Api.Tests;

/// <summary>
/// Step 16 (criterion 5): a failed request can be followed by its request id through the logs of every service it touched.
/// Every log line written while a request runs carries the RequestId and the TraceId as scope values (the JSON console prints
/// them), and the call to the store and to the hint service carries the W3C traceparent header, so the trace id is the same
/// in all three services. The expected shapes are written out here from the W3C trace context text, not read from the code.
/// </summary>
public class RequestTracingTests
{
    private const string requestIdHeader = "X-Request-Id";
    private const string trainingFailureHeader = "X-Training-Failure";
    private const string requestIdName = "RequestId";
    private const string traceIdName = "TraceId";

    // The web server writes "Request starting" and "Request finished" outside our middleware, so they cannot carry our scope.
    private const string serverCategory = "Microsoft.AspNetCore.Hosting.Diagnostics";

    // 32 lowercase hexadecimal characters (16 bytes), as in the W3C trace context.
    private static readonly Regex traceIdPattern = new("^[0-9a-f]{32}$");

    // version 00, trace id (32 hex), parent span id (16 hex), flags 00 or 01.
    private static readonly Regex traceparentPattern = new("^00-(?<trace>[0-9a-f]{32})-[0-9a-f]{16}-0[01]$");

    // A line written after the response was sent still arrives in a few milliseconds; this only stops a failing test from waiting long.
    private static readonly TimeSpan lineGuard = TimeSpan.FromSeconds(5);

    private const string hintAnswer = """{"hint":{"action":{"type":"move","direction":"south"},"explanation":"South is open."},"source":"model","fallbackReason":null,"requestId":"x"}""";

    [Fact]
    public async Task Failed_save_request_id_appears_in_game_api_and_session_store_logs()
    {
        // Arrange: both services write their log lines to a collector that keeps scopes.
        var gameLogs = new ScopeCollector();
        var storeLogs = new ScopeCollector();
        await using var host = await SplitHost.StartAsync(extraLogProvider: gameLogs, storeLogProvider: storeLogs);
        var id = await CreateSessionAsync(host, ReferenceBoardId);
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/sessions/{id}/actions") { Content = Json("{\"type\":\"move\",\"direction\":\"east\"}") };
        request.Headers.Add(requestIdHeader, "req-16-fail");
        request.Headers.Add(trainingFailureHeader, "after-write");

        // Act
        using var response = await host.Game.SendAsync(request);

        // Assert: the teaching failure answered 500, and each service wrote "Save failed" inside a RequestId scope of that id.
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var gameLine = await gameLogs.WaitForAsync(IsSaveFailedWithId).WaitAsync(lineGuard);
        var storeLine = await storeLogs.WaitForAsync(IsSaveFailedWithId).WaitAsync(lineGuard);
        Assert.Equal("req-16-fail", gameLine.Scope[requestIdName]);
        Assert.Equal("req-16-fail", storeLine.Scope[requestIdName]);
        Assert.Matches(traceIdPattern, gameLine.Scope[traceIdName]);
        Assert.Matches(traceIdPattern, storeLine.Scope[traceIdName]);

        static bool IsSaveFailedWithId(ScopedLine line)
        {
            return line.Text.StartsWith("Save failed", StringComparison.Ordinal) && line.Scope.GetValueOrDefault(requestIdName) == "req-16-fail";
        }
    }

    [Fact]
    public async Task Every_log_line_of_a_request_carries_RequestId_and_TraceId()
    {
        // Arrange: a session exists; only the lines of the move under test are kept.
        var gameLogs = new ScopeCollector();
        await using var host = await SplitHost.StartAsync(extraLogProvider: gameLogs);
        var id = await CreateSessionAsync(host, ReferenceBoardId);
        gameLogs.Clear();

        // Act
        using var response = await MoveAsync(host, id, "east", "req-16-lines");
        await gameLogs.WaitForAsync(line => line.Text.StartsWith("Game action req-16-lines completed", StringComparison.Ordinal)).WaitAsync(lineGuard);

        // Assert: more than one line was written, and each one (but the two the web server writes outside our middleware) names the request.
        var inOurPipeline = gameLogs.Lines.Where(line => line.Category != serverCategory).ToList();
        Assert.True(inOurPipeline.Count > 1, "expected the action line and the lines of the store call");
        foreach (var line in inOurPipeline)
        {
            Assert.True(line.Scope.GetValueOrDefault(requestIdName) == "req-16-lines", $"no RequestId scope on: {line.Category}: {line.Text}");
            Assert.Matches(traceIdPattern, line.Scope.GetValueOrDefault(traceIdName) ?? "");
        }
    }

    [Fact]
    public async Task Traceparent_is_sent_to_the_store_and_the_hint()
    {
        // Arrange: a real loopback server stands in for the store and the hint service, because the header is added by the real
        // HTTP handler of the framework (a test handler would skip it). It listens on 127.0.0.1 only.
        var session = JsonSerializer.Serialize(new StoredSession("s-trace", "reference", Academy.Rules.Rules.InitialState(ReferenceBoard.Value), ReferenceBoard.Value), JsonOptions.Web);
        await using var stub = await LoopbackStub.StartAsync(received => received.Path == "/internal/hint" ? (200, hintAnswer) : (200, session));
        var gameLogs = new ScopeCollector();
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("SESSION_STORE_URL", stub.Address);
            builder.UseSetting("HINT_URL", stub.Address);
            builder.UseSetting("FALLBACK_BOARD_FILE", TestFiles.RealFallbackBoardFile());
            builder.ConfigureTestServices(services => services.AddLogging(logging => logging.AddProvider(gameLogs)));
        });
        using var client = factory.CreateDefaultClient(new SecureChannelClient());
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/sessions/s-trace/hint") { Content = Json("{}") };
        request.Headers.Add(requestIdHeader, "req-16-trace");

        // Act
        using var response = await client.SendAsync(request);

        // Assert: the store call and the hint call each carry a valid traceparent, with the same trace id, and that id is the TraceId of the game-api log lines.
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var storeCall = stub.Requests.Single(call => call.Path == "/internal/sessions/s-trace");
        var hintCall = stub.Requests.Single(call => call.Path == "/internal/hint");
        var storeTrace = traceparentPattern.Match(storeCall.Headers.GetValueOrDefault("traceparent") ?? "");
        var hintTrace = traceparentPattern.Match(hintCall.Headers.GetValueOrDefault("traceparent") ?? "");
        Assert.True(storeTrace.Success, "the store call has no valid traceparent");
        Assert.True(hintTrace.Success, "the hint call has no valid traceparent");
        Assert.Equal(storeTrace.Groups["trace"].Value, hintTrace.Groups["trace"].Value);
        var lineOfRequest = await gameLogs.WaitForAsync(line => line.Scope.GetValueOrDefault(requestIdName) == "req-16-trace" && line.Category != serverCategory).WaitAsync(lineGuard);
        Assert.Equal(storeTrace.Groups["trace"].Value, lineOfRequest.Scope[traceIdName]);
    }
}
