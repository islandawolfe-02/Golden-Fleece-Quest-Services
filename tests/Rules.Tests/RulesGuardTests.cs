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

    // Names of the files and folders the guards look at.
    private const string solutionFileName = "GoldenFleece.slnx";
    private const string sourceFolderName = "src";
    private const string rulesFolderName = "Rules";
    private const string rulesProjectFileName = "Rules.csproj";
    private const string csharpFilePattern = "*.cs";

    // Project-file entries that would give the rules a dependency.
    private const string projectReferenceText = "ProjectReference";
    private const string packageReferenceText = "PackageReference";
    private const string frameworkReferenceText = "FrameworkReference";

    // Sample files for the guard's own test.
    private const string nestedFolderName = "Nested";
    private const string badFileName = "Bad.cs";
    private const string fineFileName = "Fine.cs";

    // Comment shapes removed before scanning (see RemoveComments).
    private const string lineCommentPattern = @"//.*";
    private const string blockCommentPattern = @"/\*[\s\S]*?\*/";

    // Walks up from the test output folder until it finds the solution file.
    internal static string FindRepositoryRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder != null && !File.Exists(Path.Combine(folder.FullName, solutionFileName)))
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
        var projectFile = Path.Combine(FindRepositoryRoot(), sourceFolderName, rulesFolderName, rulesProjectFileName);

        // Act
        var text = File.ReadAllText(projectFile);

        // Assert
        Assert.DoesNotContain(projectReferenceText, text);
        Assert.DoesNotContain(packageReferenceText, text);
        Assert.DoesNotContain(frameworkReferenceText, text);
    }

    [Fact]
    public void Rules_source_uses_no_clock_randomness_or_io()
    {
        // Arrange
        var rulesFolder = Path.Combine(FindRepositoryRoot(), sourceFolderName, rulesFolderName);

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
        var subfolder = Path.Combine(folder, nestedFolderName);
        Directory.CreateDirectory(subfolder);
        File.WriteAllText(Path.Combine(subfolder, badFileName), "class Bad { object x = new Random(); }");
        File.WriteAllText(Path.Combine(folder, fineFileName), "// Random is only a word here\nclass Fine { /* DateTime */ }");

        // Act
        List<string> problems;
        try
        {
            problems = FindForbiddenWords(folder);
        }
        finally
        {
            Directory.Delete(folder, true);
        }

        // Assert
        Assert.Equal(new[] { badFileName + " contains Random" }, problems);
    }

    // Lists "<file> contains <word>" for every forbidden whole word in the code of every .cs file
    // under the folder, subfolders included. Comments are removed first.
    // shortcut: a "//" inside a string literal is treated as a comment; fine for the rules code, which has none.
    private static List<string> FindForbiddenWords(string folder)
    {
        var problems = new List<string>();
        foreach (var sourceFile in Directory.GetFiles(folder, csharpFilePattern, SearchOption.AllDirectories))
        {
            var code = RemoveComments(File.ReadAllText(sourceFile));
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

    // Removes block comments, then line comments, so words inside comments are not counted.
    private static string RemoveComments(string code)
    {
        var withoutBlockComments = Regex.Replace(code, blockCommentPattern, "");
        return Regex.Replace(withoutBlockComments, lineCommentPattern, "");
    }
}
