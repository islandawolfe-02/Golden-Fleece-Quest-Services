using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Academy.Rules;
using Academy.Shared;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Academy.Api.Tests;

/// <summary>
/// How game-api turns an unexpected answer from the session-store into an error. The store is a stub that sends
/// exactly one fixed answer, so each case is deterministic.
/// </summary>
public class StoreClientErrorTests
{
    private const string storeAddress = "http://session-store.test";
    private const string sessionsUrl = "/api/sessions";

    // The reference board, written by hand (plan reference board).
    private const string referenceBoardJson = """{"id":"reference","name":"Reference treasure hunt","width":3,"height":3,"start":{"x":0,"y":0},"walls":[{"x":1,"y":1}],"treasures":[{"id":"t1","x":2,"y":0,"value":10}],"exit":{"x":2,"y":2},"initialMoves":6}""";

    // A stored session the stub returns on GET: the reference start state.
    private const string storedSessionJson =
        "{\"sessionId\":\"s1\",\"boardId\":\"reference\",\"state\":{\"position\":{\"x\":0,\"y\":0},\"movesRemaining\":6,\"score\":0,\"collected\":[],\"status\":\"playing\"},\"board\":" + referenceBoardJson + "}";

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(answer(request));
        }
    }

    private static HttpResponseMessage JsonAnswer(HttpStatusCode status, string json)
    {
        return new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }

    private static HttpSessionStoreClient ClientThatAnswers(HttpResponseMessage answer)
    {
        var http = new HttpClient(new StubHandler(_ => answer)) { BaseAddress = new Uri(storeAddress) };
        return new HttpSessionStoreClient(http, StoreResilienceSettings.Default, TimeProvider.System, Microsoft.Extensions.Logging.Abstractions.NullLogger<HttpSessionStoreClient>.Instance);
    }

    private static Session ReferenceSession()
    {
        var state = new GameState(new Position(0, 0), 6, 0, [], "playing");
        return new Session("s1", "reference", state, Academy.Shared.ReferenceBoard.Value);
    }

    [Fact]
    public async Task Store_404_on_save_becomes_404_NOT_FOUND_through_game_api()
    {
        // Arrange: the store knows the session on GET, then says 404 when the move is saved (the session vanished).
        var stub = new StubHandler(request => request.Method == HttpMethod.Get
            ? JsonAnswer(HttpStatusCode.OK, storedSessionJson)
            : JsonAnswer(HttpStatusCode.NotFound, "{\"code\":\"NOT_FOUND\",\"message\":\"Session not found\",\"requestId\":\"r1\"}"));
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("SESSION_STORE_URL", storeAddress);
            builder.ConfigureTestServices(services =>
            {
                services.AddHttpClient<ISessionStore, HttpSessionStoreClient>().ConfigurePrimaryHttpMessageHandler(() => stub);
            });
        });
        using var game = factory.CreateDefaultClient(new SecureChannelClient());
        using var body = new StringContent("{\"type\":\"move\",\"direction\":\"east\"}", Encoding.UTF8, "application/json");

        // Act
        using var response = await game.PostAsync($"{sessionsUrl}/s1/actions", body);
        var error = await response.Content.ReadFromJsonAsync<JsonNode>();

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("NOT_FOUND", error!["code"]!.GetValue<string>());
    }

    [Fact]
    public async Task Gateway_502_to_a_save_is_an_unavailable_store_with_the_result_unknown()
    {
        // Arrange: a proxy answers 502 to a write, so the store may or may not have committed it.
        var client = ClientThatAnswers(new HttpResponseMessage(HttpStatusCode.BadGateway));

        // Act
        var failure = await Assert.ThrowsAsync<Academy.Shared.StoreUnavailableFailure>(() => client.SaveAsync(ReferenceSession(), "r1"));

        // Assert
        Assert.True(failure.ResultUnknown);
    }

    [Theory]
    [InlineData("text/html")]
    [InlineData("text/html; charset=utf-7")]
    public async Task Html_500_from_the_store_still_names_the_status_in_the_error(string contentType)
    {
        // Arrange: a proxy in front of the store answers (with 500; a 502, 503 or 504 is now a STORE_UNAVAILABLE, step 11) with an HTML page, not our JSON error body. The second case
        // names a character set .NET cannot read as JSON, which fails differently from a plain parse error.
        var html = new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = new StringContent("<html>Internal Server Error</html>") };
        html.Content.Headers.ContentType = System.Net.Http.Headers.MediaTypeHeaderValue.Parse(contentType);
        var client = ClientThatAnswers(html);

        // Act
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => client.SaveAsync(ReferenceSession(), "r1"));

        // Assert
        Assert.Equal("The session-store answered 500 (no error body).", error.Message);
    }

    [Fact]
    public async Task Store_200_with_an_empty_object_is_a_bad_store_response()
    {
        // Arrange: valid JSON, but none of the fields a stored session must have.
        var client = ClientThatAnswers(JsonAnswer(HttpStatusCode.OK, "{}"));

        // Act
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => client.LoadAsync("s1", "r1"));

        // Assert
        Assert.StartsWith("Bad store response:", error.Message);
    }
}
