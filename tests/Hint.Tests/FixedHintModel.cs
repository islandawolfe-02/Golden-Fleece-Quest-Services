using Academy.Hint;
using Academy.Rules;

namespace Academy.Hint.Tests;

/// <summary>A model that always gives the answer a test chose, and counts how many times it was asked.</summary>
internal sealed class FixedHintModel(ModelReply reply) : IHintModelClient
{
    /// <summary>How many times the model was asked.</summary>
    internal int Calls { get; private set; }

    public Task<ModelReply> AskAsync(Board board, GameState state, int stateVersion, string requestId)
    {
        Calls++;
        return Task.FromResult(reply);
    }
}
