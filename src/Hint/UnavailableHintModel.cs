using Academy.Rules;

namespace Academy.Hint;

// shortcut: the model is never reachable until step 12 adds the HTTP client through the egress gateway, so every hint is the "unavailable" fallback; step 12 replaces this registration.
/// <summary>Stand-in model client for step 11 (no network yet): always reports that the model cannot be reached.</summary>
public sealed class UnavailableHintModel : IHintModelClient
{
    public Task<ModelReply> AskAsync(Board board, GameState state, int stateVersion, string requestId)
    {
        return Task.FromResult(new ModelReply(ModelOutcome.Unavailable));
    }
}
