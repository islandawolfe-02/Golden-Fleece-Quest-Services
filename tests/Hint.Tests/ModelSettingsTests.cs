using Microsoft.Extensions.Configuration;
using Xunit;

namespace Academy.Hint.Tests;

/// <summary>Step 12: the MODEL_URL setting is checked at start-up, and the error names the setting.</summary>
public class ModelSettingsTests
{
    private static IConfiguration ConfigWith(string? value)
    {
        var values = new Dictionary<string, string?> { ["MODEL_URL"] = value };
        return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    }

    [Fact]
    public void Valid_http_address_is_returned()
    {
        // Arrange and Act
        var url = ModelSettings.ReadUrl(ConfigWith("http://127.0.0.1:5056"));

        // Assert
        Assert.Equal("http://127.0.0.1:5056/", url.ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not a url")]
    [InlineData("/relative/path")]
    [InlineData("ftp://model.test")]
    public void Missing_or_bad_address_throws_and_names_the_setting(string? value)
    {
        // Arrange and Act
        var error = Assert.Throws<InvalidOperationException>(() => ModelSettings.ReadUrl(ConfigWith(value)));

        // Assert
        Assert.Contains("MODEL_URL", error.Message);
    }
}
