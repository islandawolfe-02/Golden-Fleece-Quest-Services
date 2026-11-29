using System.Net;
using Academy.Shared;
using Microsoft.Extensions.Http.Resilience;
using Polly;
using Polly.CircuitBreaker;
using Polly.Retry;
using Polly.Timeout;

namespace Academy.Api;

// >>> P5 owned: step 11 (ADR 0006), the pipeline around every game-api to session-store call: total timeout, retry (reads only), circuit breaker, attempt timeout
/// <summary>
/// Builds the resilience pipeline of the session-store client with visible steps (not a hidden default). The numbers
/// come from <see cref="StoreResilienceSettings"/>.
/// Order, outermost first: circuit breaker, total timeout, retry, attempt timeout. The breaker sits OUTSIDE the retry, so it
/// counts one outcome per request: one failed read (all its tries) is one failure and cannot open the breaker on its own,
/// and a read that ran out of total time counts too. The attempt timeout is inside, so a slow call becomes a failure first.
/// </summary>
public static class StoreResilience
{
    private const string pipelineName = "session-store";

    /// <summary>Adds the pipeline to the store client.</summary>
    public static IHttpClientBuilder AddStoreResilience(this IHttpClientBuilder client)
    {
        client.AddResilienceHandler(pipelineName, (pipeline, context) =>
        {
            var settings = context.ServiceProvider.GetRequiredService<StoreResilienceSettings>();
            // The clock comes from DI, so a test can move time without sleeping.
            pipeline.TimeProvider = context.ServiceProvider.GetRequiredService<TimeProvider>();

            pipeline.AddCircuitBreaker(new CircuitBreakerStrategyOptions<HttpResponseMessage>
            {
                FailureRatio = settings.BreakerFailureRatio,
                MinimumThroughput = settings.BreakerMinimumThroughput,
                SamplingDuration = settings.BreakerSamplingDuration,
                BreakDuration = settings.BreakerBreakDuration,
                ShouldHandle = async args => await IsStoreOutageAsync(args.Outcome, args.Context.CancellationToken),
            });

            // Only a read has a total time (all its tries); a write has one try, so its attempt timeout is its total.
            pipeline.AddTimeout(new TimeoutStrategyOptions
            {
                TimeoutGenerator = args => ValueTask.FromResult(IsRead(args.Context) ? settings.ReadTotalTimeout : Timeout.InfiniteTimeSpan),
            });

            // Only a read may be tried again: a blind second write is the double-move risk (ADR 0006, "retry only where safe").
            pipeline.AddRetry(new RetryStrategyOptions<HttpResponseMessage>
            {
                MaxRetryAttempts = settings.ReadRetryCount,
                BackoffType = DelayBackoffType.Exponential,
                Delay = settings.ReadRetryBaseDelay,
                UseJitter = true,
                ShouldHandle = async args => IsRead(args.Context) && await IsStoreOutageAsync(args.Outcome, args.Context.CancellationToken),
            });

            pipeline.AddTimeout(new TimeoutStrategyOptions
            {
                TimeoutGenerator = args => ValueTask.FromResult(IsRead(args.Context) ? settings.ReadAttemptTimeout : settings.WriteAttemptTimeout),
            });
        });
        return client;
    }

    /// <summary>
    /// True when the outcome means "the store is not working right now": a connection failure, a timeout, or a 502, 503 or 504.
    /// A 4xx is our own bug and a 500 is SAVE_FAILED or a defect: trying again would not help, and they must not open the breaker.
    /// One 503 is not an outage either: the store's own "database busy, nothing was changed" answer comes from a store that is
    /// up and answering, so it must not open the breaker (a busy second is not a dead service).
    /// </summary>
    internal static async ValueTask<bool> IsStoreOutageAsync(Outcome<HttpResponseMessage> outcome, CancellationToken cancellationToken)
    {
        if (outcome.Exception is not null)
        {
            return outcome.Exception is HttpRequestException
                || outcome.Exception is TimeoutRejectedException
                || outcome.Exception is TaskCanceledException { InnerException: TimeoutException };
        }

        var response = outcome.Result;
        if (response is null || !IsUnavailableStatus(response.StatusCode))
        {
            return false;
        }

        return !StoreBusyAnswer.Matches(await StoreErrors.ReadAsync(response, cancellationToken));
    }

    /// <summary>True for 502, 503 and 504, the three answers that mean the store (or the way to it) is down.</summary>
    internal static bool IsUnavailableStatus(HttpStatusCode? status)
    {
        return status == HttpStatusCode.BadGateway
            || status == HttpStatusCode.ServiceUnavailable
            || status == HttpStatusCode.GatewayTimeout;
    }

    private static bool IsRead(ResilienceContext context)
    {
        var request = context.GetRequestMessage();
        return request is not null && request.Method == HttpMethod.Get;
    }
}
// <<< P5 owned
