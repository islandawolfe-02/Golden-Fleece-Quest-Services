using Academy.Rules;

namespace Academy.Hint;

// RED stub (step 12): always "unavailable", so the new tests fail on behaviour. The next commit makes the call.
public sealed class HttpHintModelClient(HttpClient http, ModelResilienceSettings settings, ILogger<HttpHintModelClient> log) : IHintModelClient
{
    public Task<ModelReply> AskAsync(Board board, GameState state, int stateVersion, string requestId)
    {
        return Task.FromResult(new ModelReply(ModelOutcome.Unavailable));
    }
}
