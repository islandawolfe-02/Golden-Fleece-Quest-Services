using Xunit;

namespace Academy.Rules.Tests;

/// <summary>
/// Guards that keep the rules project pure. They pass from the start and protect every later step.
/// </summary>
public class RulesGuardTests
{
    // Words that would mean the rules use a clock, randomness, a file, the network or the console.
    private static readonly string[] forbiddenWords =
        { "Random", "DateTime", "File.", "HttpClient", "Console" };

    // Walks up from the test output folder until it finds the solution file.
    private static string FindRepositoryRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder != null && !File.Exists(Path.Combine(folder.FullName, "GoldenFleece.slnx")))
        {
            folder = folder.Parent;
        }

        Assert.NotNull(folder);
        return folder.FullName;
    }

    [Fact]
    public void Rules_project_has_no_references()
    {
        // Arrange
        var projectFile = Path.Combine(FindRepositoryRoot(), "src", "Rules", "Rules.csproj");

        // Act
        var text = File.ReadAllText(projectFile);

        // Assert
        Assert.DoesNotContain("ProjectReference", text);
        Assert.DoesNotContain("PackageReference", text);
        Assert.DoesNotContain("FrameworkReference", text);
    }

    [Fact]
    public void Rules_source_uses_no_clock_randomness_or_io()
    {
        // Arrange
        var rulesFolder = Path.Combine(FindRepositoryRoot(), "src", "Rules");
        var sourceFiles = Directory.GetFiles(rulesFolder, "*.cs");

        // Act
        var problems = new List<string>();
        foreach (var sourceFile in sourceFiles)
        {
            var text = File.ReadAllText(sourceFile);
            foreach (var word in forbiddenWords)
            {
                if (text.Contains(word))
                {
                    problems.Add($"{Path.GetFileName(sourceFile)} contains {word}");
                }
            }
        }

        // Assert
        Assert.Empty(problems);
    }
}
