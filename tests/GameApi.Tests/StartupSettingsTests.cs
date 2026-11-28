using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Academy.Api.Tests;

/// <summary>game-api must refuse to start without a usable address for the session-store (fail fast).</summary>
public class StartupSettingsTests
{
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not a url")]
    [InlineData("/relative/path")]
    public void Missing_or_invalid_SESSION_STORE_URL_stops_startup_and_names_the_setting(string address)
    {
        // Arrange: the setting is always set explicitly, so a SESSION_STORE_URL in the shell cannot change the result.
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("SESSION_STORE_URL", address);
        });

        // Act
        var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        // Assert
        Assert.Contains("SESSION_STORE_URL", error.ToString());
    }
}
