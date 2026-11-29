extern alias hint;
extern alias store;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Academy.Contract.Tests;

/// <summary>
/// Starts one of the three services in memory and reads the OpenAPI document it serves at /openapi/v1.json.
/// Nothing here opens a socket: the host is the in-memory test server.
/// </summary>
internal static class ServiceDocuments
{
    private const string documentPath = "/openapi/v1.json";

    // Any absolute address works: the OpenAPI route never calls the other services.
    private const string anyServiceAddress = "http://service.test";

    private static readonly string[] httpMethods = ["get", "post", "put", "patch", "delete"];

    /// <summary>The endpoints (method, path, status codes) the service's OpenAPI document lists. Fails the test when it serves no document.</summary>
    internal static async Task<IReadOnlyList<Endpoint>> ReadAsync(string service)
    {
        using var client = StartClient(service, out var disposeFactory, out _);
        try
        {
            using var response = await client.GetAsync(documentPath);
            Assert.True(response.IsSuccessStatusCode, $"{service}: GET {documentPath} answered {(int)response.StatusCode}");
            var document = JsonNode.Parse(await response.Content.ReadAsStringAsync());
            return ReadEndpoints(document!);
        }
        finally
        {
            disposeFactory();
        }
    }

    /// <summary>Starts the service in memory, lets the function read something from its services, and stops it.</summary>
    internal static T ReadFromServices<T>(string service, Func<IServiceProvider, T> read)
    {
        using var client = StartClient(service, out var disposeFactory, out var services);
        try
        {
            return read(services);
        }
        finally
        {
            disposeFactory();
        }
    }

    private static HttpClient StartClient(string service, out Action disposeFactory, out IServiceProvider services)
    {
        var databaseFile = Path.Combine(Path.GetTempPath(), "gfq-contract-" + Guid.NewGuid().ToString("N") + ".db");
        switch (service)
        {
            case DocumentedEndpoints.GameApi:
                var gameFactory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
                {
                    builder.UseSetting("SESSION_STORE_URL", anyServiceAddress);
                    builder.UseSetting("FALLBACK_BOARD_FILE", RepositoryFiles.FallbackBoardFile());
                });
                disposeFactory = gameFactory.Dispose;
                services = gameFactory.Services;
                return gameFactory.CreateClient();
            case DocumentedEndpoints.SessionStore:
                var storeFactory = new WebApplicationFactory<store::Program>().WithWebHostBuilder(builder =>
                    builder.UseSetting("GAME_DB", databaseFile));
                disposeFactory = storeFactory.Dispose;
                services = storeFactory.Services;
                return storeFactory.CreateClient();
            case DocumentedEndpoints.Hint:
                var hintFactory = new WebApplicationFactory<hint::Program>().WithWebHostBuilder(builder =>
                    builder.UseSetting("MODEL_URL", anyServiceAddress));
                disposeFactory = hintFactory.Dispose;
                services = hintFactory.Services;
                return hintFactory.CreateClient();
            default:
                throw new ArgumentException($"Unknown service '{service}'.", nameof(service));
        }
    }

    // The document lists "paths": { "/api/sessions": { "post": { "responses": { "201": {...}, "400": {...} } } } }.
    private static List<Endpoint> ReadEndpoints(JsonNode document)
    {
        var endpoints = new List<Endpoint>();
        var paths = document["paths"]?.AsObject();
        if (paths is null)
        {
            return endpoints;
        }

        foreach (var (path, pathItem) in paths)
        {
            foreach (var method in httpMethods)
            {
                var operation = pathItem?[method];
                if (operation is null)
                {
                    continue;
                }

                endpoints.Add(new Endpoint(method.ToUpperInvariant(), path, ReadStatuses(operation)));
            }
        }

        return endpoints;
    }

    private static HashSet<int> ReadStatuses(JsonNode operation)
    {
        var statuses = new HashSet<int>();
        var responses = operation["responses"]?.AsObject();
        if (responses is null)
        {
            return statuses;
        }

        foreach (var (statusText, _) in responses)
        {
            if (int.TryParse(statusText, out var status))
            {
                statuses.Add(status);
            }
        }

        return statuses;
    }
}
