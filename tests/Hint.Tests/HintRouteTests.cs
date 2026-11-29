using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Academy.Hint.Tests;

/// <summary>
/// Step 11: POST /internal/hint and the health routes on an in-memory host. Bodies are written by hand, in the shape
/// game-api sends (the reference board, camelCase).
/// </summary>
public class HintRouteTests
{
    private const string hintUrl = "/internal/hint";
    private const string referenceBoardJson = """{"id":"reference","name":"Reference treasure hunt","width":3,"height":3,"start":{"x":0,"y":0},"walls":[{"x":1,"y":1}],"treasures":[{"id":"t1","x":2,"y":0,"value":10}],"exit":{"x":2,"y":2},"initialMoves":6}""";
    private const string startStateJson = """{"position":{"x":0,"y":0},"movesRemaining":6,"score":0,"collected":[],"status":"playing"}""";

    private static string BodyWith(string boardJson, string stateJson)
    {
        return "{\"board\":" + boardJson + ",\"state\":" + stateJson + ",\"stateVersion\":0}";
    }

    private static StringContent Json(string text)
    {
        return new StringContent(text, Encoding.UTF8, "application/json");
    }

    private static WebApplicationFactory<Program> FactoryWith(FixedHintModel? model)
    {
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            // The service refuses to start without the model address; no call is made to it in these tests.
            builder.UseSetting("MODEL_URL", "http://model.test");
            if (model is not null)
            {
                builder.ConfigureTestServices(services => services.AddSingleton<IHintModelClient>(model));
            }
        });
    }

    [Fact]
    public async Task Valid_request_gets_the_advice_the_model_gave_with_the_request_id()
    {
        // Arrange
        var model = new FixedHintModel(new ModelReply(ModelOutcome.Answered, "south", "South is open."));
        await using var factory = FactoryWith(model);
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, hintUrl) { Content = Json(BodyWith(referenceBoardJson, startStateJson)) };
        request.Headers.Add("X-Request-Id", "req-hint-route");

        // Act
        using var response = await client.SendAsync(request);
        var body = await response.Content.ReadFromJsonAsync<JsonNode>();

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("south", body!["hint"]!["action"]!["direction"]!.GetValue<string>());
        Assert.Equal("move", body["hint"]!["action"]!["type"]!.GetValue<string>());
        Assert.Equal("South is open.", body["hint"]!["explanation"]!.GetValue<string>());
        Assert.Equal("model", body["source"]!.GetValue<string>());
        Assert.Null(body["fallbackReason"]);
        Assert.Equal("req-hint-route", body["requestId"]!.GetValue<string>());
        Assert.Equal(1, model.Calls);
    }

    [Fact]
    public async Task Unavailable_model_gives_the_unavailable_fallback_through_the_route()
    {
        // Arrange: the model cannot be reached (step 12 replaced the always-unavailable stand-in, so the outcome is set here).
        var model = new FixedHintModel(new ModelReply(ModelOutcome.Unavailable));
        await using var factory = FactoryWith(model);
        using var client = factory.CreateClient();

        // Act
        using var response = await client.PostAsync(hintUrl, Json(BodyWith(referenceBoardJson, startStateJson)));
        var body = await response.Content.ReadFromJsonAsync<JsonNode>();

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("fallback", body!["source"]!.GetValue<string>());
        Assert.Equal("unavailable", body["fallbackReason"]!.GetValue<string>());
        Assert.Equal("east", body["hint"]!["action"]!["direction"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_finished_game_gets_a_null_hint_and_the_model_is_not_called()
    {
        // Arrange
        var model = new FixedHintModel(new ModelReply(ModelOutcome.Answered, "east", "Never used."));
        await using var factory = FactoryWith(model);
        using var client = factory.CreateClient();
        var wonState = """{"position":{"x":2,"y":2},"movesRemaining":2,"score":10,"collected":["t1"],"status":"won"}""";

        // Act
        using var response = await client.PostAsync(hintUrl, Json(BodyWith(referenceBoardJson, wonState)));
        var body = await response.Content.ReadFromJsonAsync<JsonNode>();

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Null(body!["hint"]);
        Assert.Equal(0, model.Calls);
    }

    [Theory]
    [InlineData("not json at all")]
    [InlineData("{}")]
    [InlineData("""{"state":{"position":{"x":0,"y":0},"movesRemaining":6,"score":0,"collected":[],"status":"playing"},"stateVersion":0}""")]
    [InlineData("""{"board":{"id":"reference","name":"n","width":3,"height":3,"start":{"x":0,"y":0},"walls":[],"treasures":[],"exit":{"x":2,"y":2},"initialMoves":6},"stateVersion":0}""")]
    [InlineData("""{"board":{"id":"reference","name":"n","width":3,"height":3,"start":{"x":0,"y":0},"treasures":[],"exit":{"x":2,"y":2},"initialMoves":6},"state":{"position":{"x":0,"y":0},"movesRemaining":6,"score":0,"collected":[],"status":"playing"},"stateVersion":0}""")]
    [InlineData("""{"board":{"id":"reference","name":"n","width":3,"height":3,"start":{"x":0,"y":0},"walls":[],"treasures":[],"exit":{"x":2,"y":2},"initialMoves":6},"state":{"movesRemaining":6,"score":0,"collected":[],"status":"playing"},"stateVersion":0}""")]
    [InlineData("""{"board":{"id":"reference","name":"n","width":3,"height":3,"start":{"x":0,"y":0},"walls":[],"treasures":[],"exit":{"x":2,"y":2},"initialMoves":6},"state":{"position":{"x":0,"y":0},"movesRemaining":6,"score":0,"status":"playing"},"stateVersion":0}""")]
    [InlineData("""{"board":{"id":"reference","name":"n","width":0,"height":3,"start":{"x":0,"y":0},"walls":[],"treasures":[],"exit":{"x":2,"y":2},"initialMoves":6},"state":{"position":{"x":0,"y":0},"movesRemaining":6,"score":0,"collected":[],"status":"playing"},"stateVersion":0}""")]
    [InlineData("""{"board":{"id":"reference","name":"n","width":3,"height":3,"start":{"x":0,"y":0},"walls":[null],"treasures":[],"exit":{"x":2,"y":2},"initialMoves":6},"state":{"position":{"x":0,"y":0},"movesRemaining":6,"score":0,"collected":[],"status":"playing"},"stateVersion":0}""")]
    public async Task Request_with_a_bad_or_incomplete_body_is_400_INVALID_REQUEST_with_the_request_id(string badBody)
    {
        // Arrange
        var model = new FixedHintModel(new ModelReply(ModelOutcome.Answered, "east", "Never used."));
        await using var factory = FactoryWith(model);
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, hintUrl) { Content = Json(badBody) };
        request.Headers.Add("X-Request-Id", "req-hint-bad");

        // Act
        using var response = await client.SendAsync(request);
        var body = await response.Content.ReadFromJsonAsync<JsonNode>();

        // Assert: refused before the advisor, so the model was never asked.
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("INVALID_REQUEST", body!["code"]!.GetValue<string>());
        Assert.Equal("req-hint-bad", body["requestId"]!.GetValue<string>());
        Assert.Equal(0, model.Calls);
    }

    [Fact]
    public async Task Body_not_sent_as_json_is_400_INVALID_REQUEST()
    {
        // Arrange
        await using var factory = FactoryWith(null);
        using var client = factory.CreateClient();

        // Act
        using var response = await client.PostAsync(hintUrl, new StringContent(BodyWith(referenceBoardJson, startStateJson), Encoding.UTF8, "text/plain"));

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("/health")]
    [InlineData("/healthz")]
    public async Task Health_routes_answer_Healthy(string path)
    {
        // Arrange
        await using var factory = FactoryWith(null);
        using var client = factory.CreateClient();

        // Act
        using var response = await client.GetAsync(path);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync());
    }
}
