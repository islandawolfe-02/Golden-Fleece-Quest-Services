using Academy.Rules;
using Academy.Shared;

namespace Academy.Hint;

// RED stub: the signatures exist so the tests compile; the behaviour is built in the GREEN commit.
public sealed class HintAdvisor(IHintModelClient model)
{
    /// <summary>The longest explanation accepted (the supplied model contract, in characters).</summary>
    public const int MaximumExplanationLength = 160;

    public static string[] PermittedDirections(Board board, GameState state)
    {
        return [];
    }

    public Task<HintReply> AdviseAsync(Board board, GameState state, int stateVersion, string requestId)
    {
        return Task.FromResult(new HintReply(null, string.Empty, null, requestId));
    }
}
