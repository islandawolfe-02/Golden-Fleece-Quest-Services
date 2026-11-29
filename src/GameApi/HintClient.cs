using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Academy.Rules;
using Academy.Shared;
using Polly.CircuitBreaker;
using Polly.Timeout;

namespace Academy.Api;

/// <summary>
/// Adapter to the hint service (HINT_URL, default http://127.0.0.1:5058). The hint service computes permitted actions,
/// validates the model answer and falls back deterministically (first permitted direction in N, E, S, W order, or null).
/// No live model, no keys.
/// </summary>
// >>> P5 owned: O9, the call goes to the C# hint service (POST /internal/hint), not the Node model, and its internal fallbackReason is logged, not passed on
public sealed class HintClient(HttpClient http, ILogger<HintClient> log)
{
    private const string hintPath = "/internal/hint";
    private const string fallbackReasonName = "fallbackReason";

    // The only fields of the hint answer that may reach the browser. Everything else the hint service sends is internal.
    private static readonly string[] publicFieldNames = ["hint", "source", "requestId", "stateVersion"];

    public async Task<JsonObject?> AskAsync(Board board, GameState state, int stateVersion, string requestId)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, hintPath)
            {
                Content = JsonContent.Create(new { board, state, stateVersion }, options: JsonOptions.Web),
            };
            request.Headers.Add("X-Request-Id", requestId);
            using var response = await http.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                log.LogWarning("Hint service returned {Status} for {RequestId}", (int)response.StatusCode, requestId);
                return null;
            }

            var reply = await response.Content.ReadFromJsonAsync<JsonObject>();
            return KeepPublicFields(reply, requestId);
        }
        // A stopped, slow or broken-circuit hint service, or one that answers 200 with something that is not JSON, is HINT_UNAVAILABLE. (A slow MODEL is handled inside the hint service, which falls back.)
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or TimeoutRejectedException or BrokenCircuitException or JsonException or NotSupportedException)
        {
            log.LogWarning("Hint service unavailable for {RequestId}: {ExceptionType}: {Reason}", requestId, ex.GetType().Name, ex.Message);
            return null;
        }
    }

    // The public body is { hint, source, requestId, stateVersion }: only those fields are copied, so a new internal field of the hint
    // service can never leak by accident. The reason for a fallback is internal: it goes to the log and is not copied.
    private JsonObject? KeepPublicFields(JsonObject? reply, string requestId)
    {
        if (reply is null)
        {
            return null;
        }

        var reason = reply[fallbackReasonName]?.ToString();
        if (!string.IsNullOrEmpty(reason))
        {
            log.LogInformation("Hint for {RequestId} used the fallback, reason {FallbackReason}", requestId, reason);
        }

        var publicReply = new JsonObject();
        foreach (var name in publicFieldNames)
        {
            if (reply.ContainsKey(name))
            {
                publicReply[name] = reply[name]?.DeepClone();
            }
        }

        return publicReply;
    }
}
// <<< P5 owned

public static class HintRegistration
{
    private const long maximumAnswerBytes = 16 * 1024;

    // >>> P5 owned: O9, the default address is the hint service's local port (plan 3.1), the HttpClient limit stays a backstop above the 3 s attempt timeout, and the pipeline is added
    public static IServiceCollection AddHintAdapter(this IServiceCollection services, IConfiguration config)
    {
        services.AddHttpClient<HintClient>(client =>
        {
            client.BaseAddress = HintSettings.ReadUrl(config);
            client.Timeout = TimeSpan.FromSeconds(5);
            // Step 20b: a hint answer is under 1 KB; nothing bigger is buffered, so a broken hint service cannot use up memory.
            client.MaxResponseContentBufferSize = maximumAnswerBytes;
        }).AddHintResilience();
        return services;
    }
    // <<< P5 owned
}
