namespace Academy.Shared;

/// <summary>One rate limit: at most PermitLimit requests in each Window. Used for a route policy and for a service backstop.</summary>
public sealed record RateLimitRule(int PermitLimit, TimeSpan Window);
