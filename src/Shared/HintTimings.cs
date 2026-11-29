namespace Academy.Shared;

/// <summary>
/// The timing number that the hint service and game-api must agree on, kept in one place so they cannot drift apart.
/// The hint service answers within its own overall deadline (2 s, ModelResilienceSettings), so game-api waits longer than that.
/// </summary>
public static class HintTimings
{
    // Why 3 s: longer than the hint service's 2 s overall deadline, so its own fallback normally answers first and
    // this timeout only catches a hint service that is hung. A test checks the nesting (Timeouts_nest_from_gateway_to_game_api).
    public static readonly TimeSpan GameApiAttemptTimeout = TimeSpan.FromSeconds(3);
}
