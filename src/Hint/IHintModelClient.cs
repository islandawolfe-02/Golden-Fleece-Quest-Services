using Academy.Rules;

namespace Academy.Hint;

/// <summary>How a call to the simulated model ended.</summary>
public enum ModelOutcome
{
    /// <summary>The model sent an answer (it still has to pass validation).</summary>
    Answered,

    /// <summary>The model did not answer in time.</summary>
    TimedOut,

    /// <summary>The model could not be reached.</summary>
    Unavailable,
}

/// <summary>
/// What the model said. Direction and Explanation only matter when the outcome is Answered, and may still be missing or wrong.
/// ModelUsedItsOwnFallback is true when the model side already fell back by itself (its source was "fallback", seen in a
/// local run without the gateway); the advice is then still checked here, but it stays labelled as a fallback.
/// </summary>
public sealed record ModelReply(ModelOutcome Outcome, string? Direction = null, string? Explanation = null, bool ModelUsedItsOwnFallback = false);

/// <summary>
/// The one seam to the simulated model (the real network client comes in step 12). A timeout or an unreachable model is
/// an expected result, so it is returned as an outcome, not thrown.
/// </summary>
public interface IHintModelClient
{
    Task<ModelReply> AskAsync(Board board, GameState state, int stateVersion, string requestId);
}
