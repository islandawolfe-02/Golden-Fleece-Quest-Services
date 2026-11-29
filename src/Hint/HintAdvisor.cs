using Academy.Rules;
using Academy.Shared;

namespace Academy.Hint;

/// <summary>
/// Gives advice on the next move. Asks the model, checks its answer with the game rules, and falls back to the first
/// permitted direction when the answer is missing, late or wrong. It only reads the board and state it is given.
/// </summary>
public sealed class HintAdvisor(IHintModelClient model)
{
    /// <summary>The longest explanation accepted (the supplied model contract, in characters).</summary>
    public const int MaximumExplanationLength = 160;

    private const string moveType = "move";
    private const string timedOutWhy = "simulated model timed out";
    private const string failedValidationWhy = "simulated model answer failed validation";
    private const string unavailableWhy = "simulated model unavailable";

    // The order of the fallback and of the permitted list: north, east, south, west (the supplied wording says N, E, S, W).
    private static readonly string[] directionOrder = ["north", "east", "south", "west"];

    /// <summary>
    /// The directions the rules accept from this state, in north, east, south, west order. Empty when the game is not
    /// being played. This is the one required LINQ query (R1); a test compares it with a plain loop.
    /// </summary>
    public static string[] PermittedDirections(Board board, GameState state)
    {
        return directionOrder
            .Where(direction => Academy.Rules.Rules.EvaluateMove(board, state, new MoveAction(moveType, direction)).Accepted)
            .ToArray();
    }

    /// <summary>The advice for this state. Never changes the board or the state.</summary>
    public async Task<HintReply> AdviseAsync(Board board, GameState state, int stateVersion, string requestId)
    {
        var permitted = PermittedDirections(board, state);
        if (permitted.Length == 0)
        {
            // Nothing to advise, so the model is not asked.
            return new HintReply(null, HintReasons.SourceFallback, null, requestId);
        }

        var reply = await model.AskAsync(board, state, stateVersion, requestId);
        switch (reply.Outcome)
        {
            case ModelOutcome.Answered when IsValid(reply, permitted):
                var advice = new HintAdvice(new HintAction(moveType, reply.Direction!), reply.Explanation!);
                // The reason is not guessed: the model's own explanation already says why it fell back.
                var source = reply.ModelUsedItsOwnFallback ? HintReasons.SourceFallback : HintReasons.SourceModel;
                return new HintReply(advice, source, null, requestId);
            case ModelOutcome.Answered:
                return Fallback(permitted, HintReasons.Validation, failedValidationWhy, requestId);
            case ModelOutcome.TimedOut:
                return Fallback(permitted, HintReasons.Timeout, timedOutWhy, requestId);
            default:
                return Fallback(permitted, HintReasons.Unavailable, unavailableWhy, requestId);
        }
    }

    // The model's answer is trusted only when its direction is one the rules accept and its explanation is usable text.
    private static bool IsValid(ModelReply reply, string[] permitted)
    {
        return reply.Direction is not null
            && permitted.Contains(reply.Direction)
            && !string.IsNullOrWhiteSpace(reply.Explanation)
            && reply.Explanation.Length <= MaximumExplanationLength;
    }

    private static HintReply Fallback(string[] permitted, string reason, string why, string requestId)
    {
        var first = permitted[0];
        var explanation = $"Fallback ({why}): {first} is the first permitted direction in N, E, S, W order.";
        return new HintReply(new HintAdvice(new HintAction(moveType, first), explanation), HintReasons.SourceFallback, reason, requestId);
    }
}
