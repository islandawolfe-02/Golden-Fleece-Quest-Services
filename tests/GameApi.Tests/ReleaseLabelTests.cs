using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Academy.Api.Tests;

/// <summary>
/// The X-Lab-Release header must report the label the image was started with (criterion 6).
/// </summary>
public class ReleaseLabelTests
{
    private const string releaseHeaderName = "X-Lab-Release";
    private const string releaseSettingName = "RELEASE_LABEL";

    // Starts the game-api host in memory; a null label leaves RELEASE_LABEL unset.
    private static async Task<string> ReadReleaseHeaderAsync(string? label)
    {
        // Arrange: the host reads RELEASE_LABEL from configuration, the same place an env var lands.
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            if (label != null)
            {
                builder.UseSetting(releaseSettingName, label);
            }
        });
        using var client = factory.CreateClient();

        // Act
        using var response = await client.GetAsync("/health");

        Assert.True(response.Headers.TryGetValues(releaseHeaderName, out var values));
        return values.Single();
    }

    [Fact]
    public async Task Release_label_header_comes_from_environment()
    {
        var header = await ReadReleaseHeaderAsync("v9.9.9");

        Assert.Equal("v9.9.9", header);
    }

    [Fact]
    public async Task Release_label_defaults_to_unknown_when_not_set()
    {
        var header = await ReadReleaseHeaderAsync(null);

        Assert.Equal("unknown", header);
    }
}
