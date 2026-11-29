namespace Academy.Shared;

/// <summary>
/// Answer of POST /internal/hint. Hint is null when there is nothing to advise. Source is "model" or "fallback".
/// FallbackReason is null, "validation", "timeout" or "unavailable"; it is internal, and game-api does not copy it
/// into the public hint answer.
/// </summary>
public sealed record HintReply(HintAdvice? Hint, string Source, string? FallbackReason, string RequestId);
