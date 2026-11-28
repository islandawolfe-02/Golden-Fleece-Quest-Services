using Xunit;

namespace Academy.SessionStore.Tests;

/// <summary>
/// The store reports its release label the same way game-api does, so one RELEASE_LABEL value means one answer.
/// </summary>
public class ReleaseLabelTests
{
    private const string releaseHeaderName = "X-Lab-Release";

    // A stray space in a manifest must not reach the header as "  v2  ".
    [Fact]
    public async Task Release_label_with_padding_is_trimmed()
    {
        // Arrange
        await using var host = StoreHost.StartWithReleaseLabel("  v2  ");

        // Act
        using var response = await host.Client.GetAsync("/health");

        // Assert
        Assert.True(response.Headers.TryGetValues(releaseHeaderName, out var values));
        Assert.Equal("v2", values.Single());
    }
}
