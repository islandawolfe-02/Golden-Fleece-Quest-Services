using System.Net;
using Microsoft.Extensions.Http.Resilience;
using Polly;
using Polly.CircuitBreaker;
using Polly.Timeout;

namespace Academy.Api;

// >>> P5 owned: O9 (ADR 0006), the pipeline around the game-api to hint call: circuit breaker, then attempt timeout
/// <summary>
/// Builds the resilience pipeline of the hint client with visible steps (plan 3.7). There is no retry: a hint is advice
/// and the player can press again, so a retry would only double the wait. The attempt timeout is longer than the hint
/// service's own 2 s deadline (<see cref="Academy.Shared.HintTimings"/>), so its fallback normally answers first.
/// </summary>
public static class HintResilience
{
    private const string pipelineName = "hint";

    // Why 0.5, 3, 30 s: open when half of the calls in the window failed; few hints are asked, so a low minimum.
    private const double breakerFailureRatio = 0.5;
    private const int breakerMinimumThroughput = 3;
    private static readonly TimeSpan breakerSamplingDuration = TimeSpan.FromSeconds(30);

    // Why 15 s: long enough for a hung hint service to recover, short enough that the player gets hints again soon.
    private static readonly TimeSpan breakerBreakDuration = TimeSpan.FromSeconds(15);

    /// <summary>Adds the pipeline to the hint client.</summary>
    public static IHttpClientBuilder AddHintResilience(this IHttpClientBuilder client)
    {
        client.AddResilienceHandler(pipelineName, (pipeline, context) =>
        {
            // The clock comes from DI, so a test can move time without sleeping.
            pipeline.TimeProvider = context.ServiceProvider.GetRequiredService<TimeProvider>();

            pipeline.AddCircuitBreaker(new CircuitBreakerStrategyOptions<HttpResponseMessage>
            {
                FailureRatio = breakerFailureRatio,
                MinimumThroughput = breakerMinimumThroughput,
                SamplingDuration = breakerSamplingDuration,
                BreakDuration = breakerBreakDuration,
                ShouldHandle = args => ValueTask.FromResult(IsHintOutage(args.Outcome)),
            });

            pipeline.AddTimeout(new TimeoutStrategyOptions { Timeout = Academy.Shared.HintTimings.GameApiAttemptTimeout });
        });
        return client;
    }

    /// <summary>True when the hint service is not working right now: a connection failure, a timeout, or a 502, 503 or 504.</summary>
    internal static bool IsHintOutage(Outcome<HttpResponseMessage> outcome)
    {
        if (outcome.Exception is not null)
        {
            return outcome.Exception is HttpRequestException
                || outcome.Exception is TimeoutRejectedException
                || outcome.Exception is TaskCanceledException { InnerException: TimeoutException };
        }

        return outcome.Result?.StatusCode == HttpStatusCode.BadGateway
            || outcome.Result?.StatusCode == HttpStatusCode.ServiceUnavailable
            || outcome.Result?.StatusCode == HttpStatusCode.GatewayTimeout;
    }
}
// <<< P5 owned
