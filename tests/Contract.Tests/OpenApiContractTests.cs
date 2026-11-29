using Xunit;

namespace Academy.Contract.Tests;

/// <summary>
/// Step 15 (criterion 7): each service serves an OpenAPI document made from its own routes, and the document must agree with
/// the endpoint tables of docs/api-endpoints.md. If a route is added without being written down, or written down without being
/// built, one of these tests fails. The document under test is read from the running service; the expected side is read from
/// the markdown file.
/// </summary>
public class OpenApiContractTests
{
    public static TheoryData<string> Services() => new()
    {
        DocumentedEndpoints.GameApi,
        DocumentedEndpoints.SessionStore,
        DocumentedEndpoints.Hint,
    };

    [Fact]
    public void Endpoint_tables_are_read_with_their_methods_paths_and_status_codes()
    {
        // Arrange and Act: the move endpoint of game-api, whose row names many statuses (a guard on the reading itself).
        var move = DocumentedEndpoints.ForService(DocumentedEndpoints.GameApi)
            .Single(endpoint => endpoint.Method == "POST" && endpoint.Path == "/api/sessions/{id}/actions");

        // Assert: the numbers are written out here from the table, not computed.
        Assert.Contains(200, move.Statuses);
        Assert.Contains(400, move.Statuses);
        Assert.Contains(404, move.Statuses);
        Assert.Contains(409, move.Statuses);
        Assert.Contains(412, move.Statuses);
        Assert.Contains(422, move.Statuses);
        Assert.Contains(500, move.Statuses);
        Assert.Contains(503, move.Statuses);
    }

    [Theory]
    [MemberData(nameof(Services))]
    public async Task OpenApi_document_lists_every_documented_endpoint_method_and_path(string service)
    {
        // Arrange
        var documented = DocumentedEndpoints.ForService(service);
        Assert.NotEmpty(documented);

        // Act
        var served = await ServiceDocuments.ReadAsync(service);

        // Assert
        var servedNames = served.Select(endpoint => endpoint.Method + " " + endpoint.Path).ToList();
        foreach (var endpoint in documented)
        {
            Assert.Contains(endpoint.Method + " " + endpoint.Path, servedNames);
        }
    }

    [Theory]
    [MemberData(nameof(Services))]
    public async Task OpenApi_document_lists_every_documented_status_code(string service)
    {
        // Arrange
        var documented = DocumentedEndpoints.ForService(service);
        Assert.NotEmpty(documented);

        // Act
        var served = await ServiceDocuments.ReadAsync(service);

        // Assert: every status the table names for an endpoint is also in that endpoint's responses.
        foreach (var endpoint in documented)
        {
            var match = served.SingleOrDefault(candidate => candidate.Method == endpoint.Method && candidate.Path == endpoint.Path);
            Assert.NotNull(match);
            foreach (var status in endpoint.Statuses)
            {
                Assert.True(match.Statuses.Contains(status), $"{service} {endpoint.Method} {endpoint.Path}: status {status} is documented but not in the OpenAPI document");
            }
        }
    }

    [Theory]
    [MemberData(nameof(Services))]
    public async Task Every_OpenAPI_path_is_documented_in_api_endpoints_md(string service)
    {
        // Arrange
        var documented = DocumentedEndpoints.ForService(service);
        Assert.NotEmpty(documented);

        // Act
        var served = await ServiceDocuments.ReadAsync(service);

        // Assert
        var documentedNames = documented.Select(endpoint => endpoint.Method + " " + endpoint.Path).ToList();
        foreach (var endpoint in served)
        {
            Assert.Contains(endpoint.Method + " " + endpoint.Path, documentedNames);
        }
    }
}
