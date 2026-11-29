using System.Net;
using System.Text.Json.Nodes;
using Academy.Rules;
using Academy.Shared;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Polly.Timeout;
using Xunit;
using static Academy.Hint.Tests.ReferenceCase;

namespace Academy.Hint.Tests;

/// <summary>
/// Step 12 (ADR 0006): the call from the hint service to the model behind the egress gateway, with its timeout, retry
/// and circuit breaker. The model is a <see cref="ScriptedModelHandler"/> (no socket) and the breaker clock is a
/// <see cref="ManualClock"/>, so nothing waits. Expected answers come from plan 3.5, written out by hand.
/// </summary>
public class HttpHintModelClientTests
{
    private const string modelAddress = "http://model.test";

    // The model's own answer shape (api-endpoints S2): a permitted direction with an explanation.
    private const string southAnswer = """{"hint":{"action":{"type":"move","direction":"south"},"explanation":"South is open."},"source":"model","requestId":"x"}""";

    // What the simulated model sends in validation mode: a direction that does not exist.
    private const string upAnswer = """{"hint":{"action":{"type":"move","direction":"up"},"explanation":"Simulated invalid answer."},"source":"model","requestId":"x"}""";

    // The production numbers, except that a retry waits no time at all.
    private static readonly ModelResilienceSettings noDelay = ModelResilienceSettings.Default with { RetryBaseDelay = TimeSpan.Zero };

    private static ServiceProvider Build(ScriptedModelHandler model, ManualClock? clock = null, LogCollector? logs = null, ModelResilienceSettings? settings = null)
    {
        var services = new ServiceCollection();
        services.AddLogging(builder =>
        {
            if (logs is not null)
            {
                builder.AddProvider(logs);
            }
        });
        services.AddSingleton<TimeProvider>(clock ?? new ManualClock());
        services.AddSingleton(settings ?? noDelay);
        services.AddHttpClient<IHintModelClient, HttpHintModelClient>(client => client.BaseAddress = new Uri(modelAddress))
            .ConfigurePrimaryHttpMessageHandler(() => model)
            .AddModelResilience();
        return services.BuildServiceProvider();
    }

    private static Task<ModelReply> AskAsync(ServiceProvider provider)
    {
        return provider.GetRequiredService<IHintModelClient>().AskAsync(Reference, PlayingAt(0, 0), 0, RequestId);
    }

    [Fact]
    public async Task Gateway_504_gives_fallback_timeout()
    {
        // Arrange: the gateway's read timeout fired, so it answers 504.
        var model = new ScriptedModelHandler().Then(HttpStatusCode.GatewayTimeout);
        using var provider = Build(model);
        var advisor = new HintAdvisor(provider.GetRequiredService<IHintModelClient>());

        // Act
        var reply = await advisor.AdviseAsync(Reference, PlayingAt(0, 0), 0, RequestId);

        // Assert: the fallback, with the reason "timeout", and the slow model was asked once (a 504 is not retried).
        Assert.Equal("fallback", reply.Source);
        Assert.Equal("timeout", reply.FallbackReason);
        Assert.Equal("east", reply.Hint!.Action.Direction);
        Assert.Equal(1, model.Calls);
    }

    [Fact]
    public async Task Our_attempt_timeout_gives_fallback_timeout()
    {
        // Arrange: the pipeline's own timeout fired (the gateway never answered).
        var model = new ScriptedModelHandler().ThenThrow(new TimeoutRejectedException("The model call timed out."));
        using var provider = Build(model);

        // Act
        var reply = await AskAsync(provider);

        // Assert
        Assert.Equal(ModelOutcome.TimedOut, reply.Outcome);
        Assert.Equal(1, model.Calls);
    }

    [Fact]
    public async Task Transient_502_is_retried_once_then_succeeds()
    {
        // Arrange: the first answer is 502, the second is the model's good answer.
        var model = new ScriptedModelHandler().Then(HttpStatusCode.BadGateway).Then(HttpStatusCode.OK, southAnswer);
        using var provider = Build(model);
        var advisor = new HintAdvisor(provider.GetRequiredService<IHintModelClient>());

        // Act
        var reply = await advisor.AdviseAsync(Reference, PlayingAt(0, 0), 0, RequestId);

        // Assert
        Assert.Equal("model", reply.Source);
        Assert.Equal("south", reply.Hint!.Action.Direction);
        Assert.Equal(2, model.Calls);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task Retries_stop_at_the_limit(HttpStatusCode answer)
    {
        // Arrange: the model keeps answering 502 or 503.
        var model = new ScriptedModelHandler().Then(answer);
        using var provider = Build(model);

        // Act
        var reply = await AskAsync(provider);

        // Assert: one try plus one retry (plan: ModelRetryCount = 1), then "unavailable".
        Assert.Equal(ModelOutcome.Unavailable, reply.Outcome);
        Assert.Equal(2, model.Calls);
    }

    [Fact]
    public async Task Refused_connection_is_retried_once_then_unavailable()
    {
        // Arrange
        var model = new ScriptedModelHandler().ThenThrow(new HttpRequestException(HttpRequestError.ConnectionError, "Connection refused."));
        using var provider = Build(model);

        // Act
        var reply = await AskAsync(provider);

        // Assert
        Assert.Equal(ModelOutcome.Unavailable, reply.Outcome);
        Assert.Equal(2, model.Calls);
    }

    [Fact]
    public async Task Breaker_opens_after_repeated_504s_and_the_model_is_not_called()
    {
        // Arrange: three requests (the minimum throughput) all end in a gateway timeout.
        var model = new ScriptedModelHandler().Then(HttpStatusCode.GatewayTimeout);
        using var provider = Build(model);
        for (var number = 0; number < 3; number++)
        {
            await AskAsync(provider);
        }

        // Act: the next request arrives while the breaker is open.
        var reply = await AskAsync(provider);

        // Assert: it fails fast as "unavailable" and the model saw only the first three.
        Assert.Equal(ModelOutcome.Unavailable, reply.Outcome);
        Assert.Equal(3, model.Calls);
    }

    [Fact]
    public async Task Breaker_half_opens_after_the_break_duration_and_closes_on_a_good_probe()
    {
        // Arrange: open the breaker, then let the break time pass and let the model recover.
        var clock = new ManualClock();
        var model = new ScriptedModelHandler().Then(HttpStatusCode.GatewayTimeout).Then(HttpStatusCode.GatewayTimeout).Then(HttpStatusCode.GatewayTimeout).Then(HttpStatusCode.OK, southAnswer);
        using var provider = Build(model, clock);
        for (var number = 0; number < 3; number++)
        {
            await AskAsync(provider);
        }

        clock.Advance(TimeSpan.FromSeconds(15) + TimeSpan.FromSeconds(1));

        // Act: the first call after the break is the probe; the next one shows the breaker closed.
        var probe = await AskAsync(provider);
        var next = await AskAsync(provider);

        // Assert
        Assert.Equal(ModelOutcome.Answered, probe.Outcome);
        Assert.Equal(ModelOutcome.Answered, next.Outcome);
        Assert.Equal(5, model.Calls);
    }

    [Fact]
    public async Task Forbidden_403_is_not_retried_and_is_logged_at_error()
    {
        // Arrange: the gateway does not allow this destination (a bug in our configuration, ADR 0003).
        var logs = new LogCollector();
        var model = new ScriptedModelHandler().Then(HttpStatusCode.Forbidden);
        using var provider = Build(model, logs: logs);

        // Act
        var reply = await AskAsync(provider);

        // Assert
        Assert.Equal(ModelOutcome.Unavailable, reply.Outcome);
        Assert.Equal(1, model.Calls);
        Assert.Contains(logs.Entries, entry => entry.Level == LogLevel.Error && entry.Text.Contains("403") && entry.Text.Contains(RequestId));
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.BadGateway)]
    public async Task Answers_other_than_504_and_timeouts_never_open_the_breaker(HttpStatusCode answer)
    {
        // Arrange: the model side keeps answering 403, 429 or 502 (ADR 0003 counts only 504 and timeouts).
        var model = new ScriptedModelHandler().Then(answer);
        using var provider = Build(model);
        for (var number = 0; number < 5; number++)
        {
            await AskAsync(provider);
        }

        var callsBefore = model.Calls;

        // Act
        await AskAsync(provider);

        // Assert: the sixth request still reached the model.
        Assert.True(model.Calls > callsBefore);
    }

    [Fact]
    public async Task Validation_mode_model_answer_up_gives_fallback_validation()
    {
        // Arrange: the model answers 200 with a direction that does not exist.
        var model = new ScriptedModelHandler().Then(HttpStatusCode.OK, upAnswer);
        using var provider = Build(model);
        var advisor = new HintAdvisor(provider.GetRequiredService<IHintModelClient>());

        // Act
        var reply = await advisor.AdviseAsync(Reference, PlayingAt(0, 0), 0, RequestId);

        // Assert: our own rules reject it, and the fallback is the first permitted direction (east).
        Assert.Equal("fallback", reply.Source);
        Assert.Equal("validation", reply.FallbackReason);
        Assert.Equal("east", reply.Hint!.Action.Direction);
        Assert.Equal(1, model.Calls);
    }

    [Fact]
    public async Task Model_own_fallback_answer_is_passed_through_as_fallback_with_its_direction_checked()
    {
        // Arrange: the simulated model fell back by itself (seen in a local run without the gateway): source "fallback", east is permitted.
        const string ownFallback = """{"hint":{"action":{"type":"move","direction":"east"},"explanation":"Fallback (simulated model timed out): east is the first permitted direction in N, E, S, W order."},"source":"fallback","requestId":"x"}""";
        var model = new ScriptedModelHandler().Then(HttpStatusCode.OK, ownFallback);
        using var provider = Build(model);
        var advisor = new HintAdvisor(provider.GetRequiredService<IHintModelClient>());

        // Act
        var reply = await advisor.AdviseAsync(Reference, PlayingAt(0, 0), 0, RequestId);

        // Assert: still labelled fallback (not model), with the model's own explanation; the reason is not guessed.
        Assert.Equal("fallback", reply.Source);
        Assert.Null(reply.FallbackReason);
        Assert.Equal("east", reply.Hint!.Action.Direction);
        Assert.StartsWith("Fallback (simulated model timed out)", reply.Hint.Explanation);
    }

    [Fact]
    public async Task Model_own_fallback_answer_with_an_impossible_direction_gives_fallback_validation()
    {
        // Arrange: the model fell back by itself, but its direction is not permitted from here (west leaves the board).
        const string badFallback = """{"hint":{"action":{"type":"move","direction":"west"},"explanation":"Fallback (x): west."},"source":"fallback","requestId":"x"}""";
        var model = new ScriptedModelHandler().Then(HttpStatusCode.OK, badFallback);
        using var provider = Build(model);
        var advisor = new HintAdvisor(provider.GetRequiredService<IHintModelClient>());

        // Act
        var reply = await advisor.AdviseAsync(Reference, PlayingAt(0, 0), 0, RequestId);

        // Assert: our own rules re-check it.
        Assert.Equal("validation", reply.FallbackReason);
        Assert.Equal("east", reply.Hint!.Action.Direction);
    }

    [Fact]
    public async Task A_200_that_is_not_json_gives_fallback_validation()
    {
        // Arrange
        var model = new ScriptedModelHandler().Then(HttpStatusCode.OK, "<html>not json</html>");
        using var provider = Build(model);

        // Act
        var reply = await AskAsync(provider);

        // Assert: an answer arrived but cannot be used, so it is a validation failure, not an outage.
        Assert.Equal(ModelOutcome.Answered, reply.Outcome);
        Assert.Null(reply.Direction);
    }

    [Fact]
    public async Task Reply_over_the_size_cap_is_unavailable()
    {
        // Arrange: a runaway reply, one byte over the cap.
        var cap = ModelResilienceSettings.Default.MaximumResponseBytes;
        var model = new ScriptedModelHandler().Then(HttpStatusCode.OK, new string('x', cap + 1));
        using var provider = Build(model);

        // Act
        var reply = await AskAsync(provider);

        // Assert
        Assert.Equal(ModelOutcome.Unavailable, reply.Outcome);
    }

    [Fact]
    public async Task Reply_that_never_ends_is_stopped_at_the_size_cap_and_is_unavailable()
    {
        // Arrange (step 14a): a reply with no announced length that would write 20 MB. The cap is 16 KB.
        var cap = ModelResilienceSettings.Default.MaximumResponseBytes;
        var runaway = new EndlessContent();
        var model = new ScriptedModelHandler().ThenContent(runaway);
        using var provider = Build(model);

        // Act
        var reply = await AskAsync(provider);

        // Assert: unavailable, and the reader gave up soon after the cap instead of taking the whole body into memory.
        Assert.Equal(ModelOutcome.Unavailable, reply.Outcome);
        Assert.True(runaway.BytesWritten < cap * 2, $"{runaway.BytesWritten} bytes were read; the cap is {cap}");
    }

    [Fact]
    public async Task Request_goes_to_the_model_path_with_the_board_state_version_and_request_id()
    {
        // Arrange
        var model = new ScriptedModelHandler().Then(HttpStatusCode.OK, southAnswer);
        using var provider = Build(model);

        // Act
        await provider.GetRequiredService<IHintModelClient>().AskAsync(Reference, PlayingAt(1, 0), 4, RequestId);

        // Assert: the supplied model contract (api-endpoints S2): POST /api/hint { board, state, stateVersion } and X-Request-Id.
        var sent = JsonNode.Parse(model.LastBody!)!;
        Assert.Equal("/api/hint", model.LastPath);
        Assert.Equal(RequestId, model.LastRequestId);
        Assert.Equal("reference", sent["board"]!["id"]!.GetValue<string>());
        Assert.Equal(1, sent["state"]!["position"]!["x"]!.GetValue<int>());
        Assert.Equal(4, sent["stateVersion"]!.GetValue<int>());
    }

    [Fact]
    public void Timeouts_nest_from_gateway_to_game_api()
    {
        // Arrange: the plan's literals (3.7), written out here: gateway read about 300 ms.
        var gatewayRead = TimeSpan.FromMilliseconds(300);
        var settings = ModelResilienceSettings.Default;

        // Act and Assert: gateway read < model attempt < hint overall deadline < game-api attempt.
        Assert.Equal(TimeSpan.FromMilliseconds(800), settings.AttemptTimeout);
        Assert.Equal(TimeSpan.FromSeconds(2), settings.OverallDeadline);
        Assert.Equal(TimeSpan.FromSeconds(3), HintTimings.GameApiAttemptTimeout);
        Assert.True(gatewayRead < settings.AttemptTimeout);
        Assert.True(settings.AttemptTimeout < settings.OverallDeadline);
        Assert.True(settings.OverallDeadline < HintTimings.GameApiAttemptTimeout);

        // With one retry the model path is 800 + 100 + 800 = 1.7 s, inside the 2 s deadline.
        var longestModelPath = settings.AttemptTimeout + settings.RetryBaseDelay + settings.AttemptTimeout;
        Assert.True(longestModelPath <= settings.OverallDeadline);
    }
}
