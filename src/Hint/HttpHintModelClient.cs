using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Academy.Rules;
using Academy.Shared;
using Polly.CircuitBreaker;
using Polly.Timeout;

namespace Academy.Hint;

/// <summary>
/// Asks the simulated model (through the egress gateway) for advice: POST /api/hint with the board, state and version
/// (the supplied model contract). A slow, refusing or unreachable model is an expected result, so it is returned as a
/// <see cref="ModelOutcome"/>, not thrown. Whether an answer is usable is decided later, by the rules (HintAdvisor).
/// </summary>
public sealed class HttpHintModelClient(HttpClient http, ModelResilienceSettings settings, ILogger<HttpHintModelClient> log) : IHintModelClient
{
    private const string modelPath = "/api/hint";
    private const string requestIdHeader = "X-Request-Id";

    public async Task<ModelReply> AskAsync(Board board, GameState state, int stateVersion, string requestId)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, modelPath)
        {
            Content = JsonContent.Create(new HintRequest(board, state, stateVersion), options: JsonOptions.Web),
        };
        request.Headers.Add(requestIdHeader, requestId);

        try
        {
            using var response = await http.SendAsync(request);
            return await ReadReplyAsync(response, requestId);
        }
        catch (TimeoutRejectedException)
        {
            log.LogWarning("The model did not answer in time for {RequestId}", requestId);
            return new ModelReply(ModelOutcome.TimedOut);
        }
        // HttpClient reports its own timeout as a TaskCanceledException wrapping a TimeoutException; any other
        // cancellation (the caller going away) is not a model timeout and is left alone.
        catch (TaskCanceledException ex) when (ex.InnerException is TimeoutException)
        {
            log.LogWarning("The model did not answer in time for {RequestId}", requestId);
            return new ModelReply(ModelOutcome.TimedOut);
        }
        catch (BrokenCircuitException)
        {
            log.LogWarning("The model circuit breaker is open; the model was not called for {RequestId}", requestId);
            return new ModelReply(ModelOutcome.Unavailable);
        }
        catch (HttpRequestException ex)
        {
            log.LogWarning("The model could not be reached for {RequestId}: {ExceptionType} {RequestError}", requestId, ex.GetType().Name, ex.HttpRequestError);
            return new ModelReply(ModelOutcome.Unavailable);
        }
    }

    // 200: an answer (maybe unusable). 504: the gateway timed out. 403 is our own configuration bug, so it is logged loudly.
    // Anything else (429, 502, 503 after the retry, ...) means the model cannot be used right now.
    private async Task<ModelReply> ReadReplyAsync(HttpResponseMessage response, string requestId)
    {
        if (response.StatusCode == HttpStatusCode.OK)
        {
            return await ReadAnswerAsync(response, requestId);
        }

        if (response.StatusCode == HttpStatusCode.GatewayTimeout)
        {
            log.LogWarning("The gateway timed out (504) waiting for the model for {RequestId}", requestId);
            return new ModelReply(ModelOutcome.TimedOut);
        }

        if (response.StatusCode == HttpStatusCode.Forbidden)
        {
            log.LogError("The egress gateway refused the model call with 403 for {RequestId}: the destination is not allowed, which is a configuration bug", requestId);
        }
        else
        {
            log.LogWarning("The model side answered {Status} for {RequestId}", (int)response.StatusCode, requestId);
        }

        return new ModelReply(ModelOutcome.Unavailable);
    }

    // The model answer is { hint: { action: { type, direction }, explanation } or null, source, requestId }.
    // A body that is too big is an outage-like fault; one that is not JSON is a bad answer, which the rules then reject as a validation failure.
    private async Task<ModelReply> ReadAnswerAsync(HttpResponseMessage response, string requestId)
    {
        var bytes = await response.Content.ReadAsByteArrayAsync();
        if (bytes.Length > settings.MaximumResponseBytes)
        {
            log.LogWarning("The model reply for {RequestId} is {Bytes} bytes, over the {Limit} byte limit", requestId, bytes.Length, settings.MaximumResponseBytes);
            return new ModelReply(ModelOutcome.Unavailable);
        }

        JsonNode? root;
        try
        {
            root = JsonNode.Parse(bytes);
        }
        catch (JsonException)
        {
            return new ModelReply(ModelOutcome.Answered);
        }

        var direction = ReadText(root?["hint"]?["action"]?["direction"]);
        var explanation = ReadText(root?["hint"]?["explanation"]);
        var usedOwnFallback = ReadText(root?["source"]) == HintReasons.SourceFallback;
        return new ModelReply(ModelOutcome.Answered, direction, explanation, usedOwnFallback);
    }

    // The text of a JSON string, or null when the node is missing or is not a string.
    private static string? ReadText(JsonNode? node)
    {
        if (node is JsonValue value && value.TryGetValue<string>(out var text))
        {
            return text;
        }

        return null;
    }
}
