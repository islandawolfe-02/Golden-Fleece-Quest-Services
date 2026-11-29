using System.Net;
using Microsoft.Extensions.Http.Resilience;
using Polly;
using Polly.CircuitBreaker;
using Polly.Retry;
using Polly.Timeout;

namespace Academy.Hint;

/// <summary>
/// Builds the resilience pipeline of the model client with visible steps (not a hidden default). The numbers come from
/// <see cref="ModelResilienceSettings"/>.
/// Order, outermost first: circuit breaker, overall deadline, retry, attempt timeout. The breaker sits OUTSIDE the retry,
/// so it counts one outcome per request, not one per try (the lesson of the store client, step 13b).
/// </summary>
public static class ModelResilience
{
    private const string pipelineName = "model";

    /// <summary>Adds the pipeline to the model client.</summary>
    public static IHttpClientBuilder AddModelResilience(this IHttpClientBuilder client)
    {
        client.AddResilienceHandler(pipelineName, (pipeline, context) =>
        {
            var settings = context.ServiceProvider.GetRequiredService<ModelResilienceSettings>();
            // The clock comes from DI, so a test can move time without sleeping.
            pipeline.TimeProvider = context.ServiceProvider.GetRequiredService<TimeProvider>();

            // Only a gateway timeout (504) or our own timeout counts: ADR 0003 says a 403, 429 or 502 must not open the breaker.
            pipeline.AddCircuitBreaker(new CircuitBreakerStrategyOptions<HttpResponseMessage>
            {
                FailureRatio = settings.BreakerFailureRatio,
                MinimumThroughput = settings.BreakerMinimumThroughput,
                SamplingDuration = settings.BreakerSamplingDuration,
                BreakDuration = settings.BreakerBreakDuration,
                ShouldHandle = args => ValueTask.FromResult(IsTimeout(args.Outcome)),
            });

            // After this long the hint answers with the fallback, whatever the model is doing.
            pipeline.AddTimeout(new TimeoutStrategyOptions { Timeout = settings.OverallDeadline });

            // Not for 504 (a slow model gets slower with more waiting), and not for 403 or 429.
            pipeline.AddRetry(new RetryStrategyOptions<HttpResponseMessage>
            {
                MaxRetryAttempts = settings.RetryCount,
                BackoffType = DelayBackoffType.Exponential,
                Delay = settings.RetryBaseDelay,
                UseJitter = true,
                ShouldHandle = args => ValueTask.FromResult(IsTransient(args.Outcome)),
            });

            pipeline.AddTimeout(new TimeoutStrategyOptions { Timeout = settings.AttemptTimeout });
        });
        // The reply is never read past the size cap: HttpClient stops buffering a body that grows beyond this and throws
        // HttpRequestException (the caller answers "unavailable"), so a runaway reply cannot fill the pod (step 14a).
        client.ConfigureHttpClient((provider, http) =>
            http.MaxResponseContentBufferSize = provider.GetRequiredService<ModelResilienceSettings>().MaximumResponseBytes);
        return client;
    }

    /// <summary>True for a gateway timeout (504) or a timeout of our own: the model was too slow.</summary>
    internal static bool IsTimeout(Outcome<HttpResponseMessage> outcome)
    {
        if (outcome.Exception is not null)
        {
            return outcome.Exception is TimeoutRejectedException
                || outcome.Exception is TaskCanceledException { InnerException: TimeoutException };
        }

        return outcome.Result?.StatusCode == HttpStatusCode.GatewayTimeout;
    }

    /// <summary>True for a blip worth one more try: a connection failure, 502 or 503.</summary>
    internal static bool IsTransient(Outcome<HttpResponseMessage> outcome)
    {
        if (outcome.Exception is not null)
        {
            return outcome.Exception is HttpRequestException;
        }

        return outcome.Result?.StatusCode == HttpStatusCode.BadGateway
            || outcome.Result?.StatusCode == HttpStatusCode.ServiceUnavailable;
    }
}
