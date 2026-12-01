using Academy.Shared;

namespace Academy.Api;

// >>> P5 owned: O8 (ADR 0006 limits), the rate limit of each public route policy, in one place
/// <summary>
/// The rate limit of each public route policy of game-api (plan 3.8). All traffic arrives from the edge proxy address,
/// so a limit is per policy, not per client: one noisy client can use up the whole policy for everyone. The real per-client
/// limit is the edge proxy's (harbour), which sees each client address (recorded in the step 14a log). The numbers are
/// proposals until the load test on the Mac; a test uses the same
/// record with small values.
/// </summary>
public sealed record GameRateLimits
{
    private static readonly TimeSpan window = TimeSpan.FromSeconds(10);

    // Why 60 per 10 s: a player clicks a few moves a second at most, so this is far above play and far below a flood.
    public RateLimitRule Moves { get; init; } = new(60, window);

    // Why 20 per 10 s: a hint asks the hint service (and a model), so it is dearer than a move.
    public RateLimitRule Hints { get; init; } = new(20, window);

    // Why 200 per 10 s: a read is cheap, and the browser may poll.
    public RateLimitRule Reads { get; init; } = new(200, window);

    // Why 20 per 10 s: starting a game writes a row, and a player starts one at a time.
    public RateLimitRule Starts { get; init; } = new(20, window);

    // Why 20 per 10 s: a page makes one handshake when it loads (and one more if the server forgot its key); each costs one key agreement.
    public RateLimitRule Handshakes { get; init; } = new(20, window);

    /// <summary>The production values.</summary>
    public static GameRateLimits Default { get; } = new();
}

/// <summary>The names of the rate limit policies, used where the limits are registered and where the routes ask for one.</summary>
public static class RatePolicies
{
    public const string Moves = "moves";
    public const string Hints = "hints";
    public const string Reads = "reads";
    public const string Starts = "starts";
    public const string Handshakes = "handshakes";
}
// <<< P5 owned
