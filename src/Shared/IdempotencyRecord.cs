namespace Academy.Shared;

/// <summary>
/// The key the game-api sends with a move it wants remembered: the key, the fingerprint of the request (see
/// IdempotencyRules.HashBody), and the answer to replay if the same request comes again.
/// </summary>
public sealed record IdempotencyRecord(string Key, string BodyHash, int ResponseStatus, string ResponseBody);

/// <summary>A remembered key as the session-store returns it: which session and request it belongs to, the answer, and the version that move produced.</summary>
public sealed record StoredIdempotency(string SessionId, string BodyHash, int ResponseStatus, string ResponseBody, long ResultVersion);
