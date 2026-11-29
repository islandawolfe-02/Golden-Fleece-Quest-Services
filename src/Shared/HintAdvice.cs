namespace Academy.Shared;

/// <summary>The action a hint suggests. Type is always "move" in this game.</summary>
public sealed record HintAction(string Type, string Direction);

/// <summary>One piece of advice: the suggested action and a short explanation (at most 160 characters).</summary>
public sealed record HintAdvice(HintAction Action, string Explanation);
