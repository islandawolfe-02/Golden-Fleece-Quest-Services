namespace Academy.Shared;

/// <summary>The Idempotency-Key was already used for another request or session; the error middleware maps it to 422 IDEMPOTENCY_KEY_REUSED.</summary>
public sealed class IdempotencyKeyReusedFailure() : Exception("The Idempotency-Key was used for a different request.");
