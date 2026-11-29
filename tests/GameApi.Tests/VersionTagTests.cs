using System.Net;
using System.Text.Json.Nodes;
using Xunit;

namespace Academy.Api.Tests;

/// <summary>Step 10 pre-fix: reading the If-Match header. Whitespace around the value is ignored; two header lines are refused.</summary>
public class VersionTagTests
{
    [Theory]
    [InlineData(" \"3\" ", IfMatchKind.Version, 3)]
    [InlineData("\t\"0\"", IfMatchKind.Version, 0)]
    [InlineData("  *  ", IfMatchKind.Any, 0)]
    [InlineData(" ", IfMatchKind.Malformed, 0)]
    public void Whitespace_around_the_If_Match_value_is_ignored(string header, IfMatchKind kind, long version)
    {
        // Arrange and Act
        var parsed = VersionTag.ParseIfMatch(header);

        // Assert
        Assert.Equal(kind, parsed.Kind);
        Assert.Equal(version, parsed.Version);
    }

    [Fact]
    public async Task Two_If_Match_header_lines_are_refused_with_400_and_GET_is_unchanged()
    {
        // Arrange: only one tag per request is understood (see VersionTag), so two lines are the same as a list.
        await using var host = await SplitHost.StartAsync();
        var id = await GameCalls.CreateSessionAsync(host, GameCalls.ReferenceBoardId);
        var before = await GameCalls.GetSessionAsync(host, id);
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/sessions/{id}/actions")
        {
            Content = GameCalls.Json("{\"type\":\"move\",\"direction\":\"east\"}"),
        };
        request.Headers.TryAddWithoutValidation("If-Match", "\"0\"");
        request.Headers.TryAddWithoutValidation("If-Match", "\"0\"");

        // Act
        using var response = await host.Game.SendAsync(request);
        var after = await GameCalls.GetSessionAsync(host, id);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True(JsonNode.DeepEquals(before, after));
    }
}
