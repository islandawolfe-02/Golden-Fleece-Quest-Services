using System.Net;
using System.Text.Json.Nodes;
using Academy.Rules;
using Academy.Shared;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Xunit;
using static Academy.Api.Tests.GameCalls;

namespace Academy.Api.Tests;

/// <summary>
/// Step 20b (final audit): the hint adapter keeps only the public fields and limits the answer size, HINT_URL is checked at
/// start-up, and the store client checks the session id on a save as it already does on a load.
/// </summary>
public class FinalAuditTests
{
    private const string sessionsUrl = "/api/sessions";

    // A hint answer with two fields that must never reach the browser: the internal reason and a made-up internal one.
    private const string answerWithExtraFields = """{"hint":{"action":{"type":"move","direction":"south"},"explanation":"South is open."},"source":"model","fallbackReason":"timeout","internalNote":"not public","requestId":"from-hint"}""";

    private static async Task<HttpResponseMessage> HintAsync(SplitHost host, string id, string requestId)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{sessionsUrl}/{id}/hint") { Content = Json("{}") };
        request.Headers.Add("X-Request-Id", requestId);
        return await host.Game.SendAsync(request);
    }

    [Fact]
    public async Task Hint_answer_keeps_only_the_public_fields_and_drops_every_other_one()
    {
        // Arrange
        await using var host = await SplitHost.StartAsync(hintHandler: new ScriptedHintHandler(HttpStatusCode.OK, answerWithExtraFields));
        var id = await CreateSessionAsync(host, ReferenceBoardId);

        // Act
        using var response = await HintAsync(host, id, "req-20b-public");
        var body = (JsonObject)await ReadJsonAsync(response);

        // Assert: exactly hint, requestId, source and stateVersion (the last two are written by game-api itself).
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["hint", "requestId", "source", "stateVersion"], body.Select(pair => pair.Key).Order().ToArray());
    }

    [Fact]
    public async Task Hint_answer_over_the_size_limit_gives_503_HINT_UNAVAILABLE()
    {
        // Arrange: a valid-looking answer padded to 100,000 characters, far above a real hint answer (under 1 KB).
        var padded = "{\"hint\":null,\"source\":\"model\",\"padding\":\"" + new string('x', 100_000) + "\"}";
        await using var host = await SplitHost.StartAsync(hintHandler: new ScriptedHintHandler(HttpStatusCode.OK, padded));
        var id = await CreateSessionAsync(host, ReferenceBoardId);

        // Act
        using var response = await HintAsync(host, id, "req-20b-big");
        var body = await ReadJsonAsync(response);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("HINT_UNAVAILABLE", body["code"]!.GetValue<string>());
    }

    private static IConfiguration ConfigWith(string? value)
    {
        var values = new Dictionary<string, string?> { ["HINT_URL"] = value };
        return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Missing_HINT_URL_uses_the_local_default(string? value)
    {
        Assert.Equal("http://127.0.0.1:5058/", HintSettings.ReadUrl(ConfigWith(value)).ToString());
    }

    [Theory]
    [InlineData("not a url")]
    [InlineData("/relative/path")]
    [InlineData("ftp://hint.test")]
    public void Bad_HINT_URL_throws_and_names_the_setting(string value)
    {
        var error = Assert.Throws<InvalidOperationException>(() => HintSettings.ReadUrl(ConfigWith(value)));
        Assert.Contains("HINT_URL", error.Message);
    }

    [Fact]
    public void Bad_HINT_URL_stops_startup_and_names_the_setting()
    {
        // Arrange: a good store address, so only the hint address is wrong.
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("SESSION_STORE_URL", "http://127.0.0.1:5057");
            builder.UseSetting("HINT_URL", "not a url");
        });

        // Act
        var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        // Assert
        Assert.Contains("HINT_URL", error.ToString());
    }

    private sealed class CountingHandler : HttpMessageHandler
    {
        internal int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }
    }

    [Theory]
    [InlineData("../other")]
    [InlineData("a/b")]
    [InlineData("")]
    public async Task Saving_a_move_for_an_id_that_cannot_be_an_id_throws_and_sends_nothing(string badId)
    {
        // Arrange
        var counter = new CountingHandler();
        var http = new HttpClient(counter) { BaseAddress = new Uri("http://session-store.test") };
        var client = new HttpSessionStoreClient(http, StoreResilienceSettings.Default, TimeProvider.System, Microsoft.Extensions.Logging.Abstractions.NullLogger<HttpSessionStoreClient>.Instance);
        var session = new Session(badId, "reference", new GameState(new Position(0, 0), 6, 0, [], "playing"), Academy.Shared.ReferenceBoard.Value);

        // Act and Assert
        await Assert.ThrowsAsync<ArgumentException>(() => client.SaveAsync(session, "req-20b-save"));
        Assert.Equal(0, counter.Calls);
    }
}
