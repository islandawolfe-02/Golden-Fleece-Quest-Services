using System.Text.RegularExpressions;
using Xunit;

namespace Academy.Rules.Tests;

/// <summary>
/// Guards that keep the rules project pure. They pass from the start and protect every later step.
/// </summary>
public class RulesGuardTests
{
    // Words that would mean the rules use a clock, randomness, a file, the network or the console.
    private static readonly string[] forbiddenWords =
        { "Random", "DateTime", "File", "HttpClient", "Console" };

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

        // Act
        var problems = FindForbiddenWords(rulesFolder);

        // Assert
        Assert.Empty(problems);
    }

    [Fact]
    public void Guard_scans_subfolders_and_ignores_comments()
    {
        // Arrange
        var folder = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        var subfolder = Path.Combine(folder, "Nested");
        Directory.CreateDirectory(subfolder);
        File.WriteAllText(Path.Combine(subfolder, "Bad.cs"), "class Bad { object x = new Random(); }");
        File.WriteAllText(Path.Combine(folder, "Fine.cs"), "// Random is only a word here\nclass Fine { /* DateTime */ }");

        // Act
        var problems = FindForbiddenWords(folder);
        Directory.Delete(folder, true);

        // Assert
        Assert.Equal(new[] { "Bad.cs contains Random" }, problems);
    }

    // Lists "<file> contains <word>" for every forbidden whole word in the code of every .cs file
    // under the folder, subfolders included. Comments are removed first.
    // shortcut: a "//" inside a string literal is treated as a comment; fine for the rules code, which has none.
    private static List<string> FindForbiddenWords(string folder)
    {
        var problems = new List<string>();
        foreach (var sourceFile in Directory.GetFiles(folder, "*.cs", SearchOption.AllDirectories))
        {
            var code = Regex.Replace(File.ReadAllText(sourceFile), @"//.*|/\*[\s\S]*?\*/", "");
            foreach (var word in forbiddenWords)
            {
                if (Regex.IsMatch(code, $@"\b{word}\b"))
                {
                    problems.Add($"{Path.GetFileName(sourceFile)} contains {word}");
                }
            }
        }

        return problems;
    }
}
