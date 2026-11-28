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
    private const string storeAddressSettingName = "SESSION_STORE_URL";
    private const string storeAddress = "http://session-store.test";

    // Starts the game-api host in memory with RELEASE_LABEL set explicitly, so a RELEASE_LABEL exported in the
    // developer's or CI shell cannot change the result.
    private static async Task<string> ReadReleaseHeaderAsync(string label)
    {
        // Arrange: the host reads RELEASE_LABEL from configuration, the same place an env var lands.
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting(releaseSettingName, label);
            // game-api needs an address for the session-store to start; nothing here calls it.
            builder.UseSetting(storeAddressSettingName, storeAddress);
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

    // An empty value is what Kubernetes gives for `value: ""`; it must mean "no label", not an empty header.
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Release_label_defaults_to_unknown_when_empty_or_blank(string label)
    {
        var header = await ReadReleaseHeaderAsync(label);

        Assert.Equal("unknown", header);
    }

    // A padded value (a stray space in a manifest) must not reach the header as "  v2  ".
    [Fact]
    public async Task Release_label_with_padding_is_trimmed()
    {
        var header = await ReadReleaseHeaderAsync("  v2  ");

        Assert.Equal("v2", header);
    }
}
