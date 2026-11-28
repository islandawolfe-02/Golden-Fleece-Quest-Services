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

    // Shapes the comment remover looks at (see RemoveComments). The literal patterns come first in the
    // list, so comment-looking text inside a literal is kept: a verbatim string, a regular string, a char.
    private const string verbatimStringPattern = @"@""(?:""""|[^""])*""";
    private const string stringPattern = @"""(?:\\.|[^""\\])*""";
    private const string charPattern = @"'(?:\\.|[^'\\])+'";
    private const string lineCommentPattern = @"//.*";
    private const string blockCommentPattern = @"/\*[\s\S]*?\*/";
    private const string lineCommentStart = "//";
    private const string blockCommentStart = "/*";

    [Fact]
    public void Rules_project_has_no_references()
    {
        // Arrange
        var projectFile = Path.Combine(TestPaths.FindRepositoryRoot(), sourceFolderName, rulesFolderName, rulesProjectFileName);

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
        var rulesFolder = Path.Combine(TestPaths.FindRepositoryRoot(), sourceFolderName, rulesFolderName);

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

    [Fact]
    public void Guard_finds_code_after_a_line_comment_that_contains_a_block_opener()
    {
        // Arrange (the "/*" inside the line comment must not hide the real code below it)
        var folder = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, badFileName), "// legacy /* todo\nvar r = new Random();\n/* end */");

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

    [Fact]
    public void Guard_finds_code_after_a_string_literal_that_looks_like_a_comment_opener()
    {
        // Arrange (the "/*" is text inside a string, so it must not start a comment that hides the code below)
        var folder = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, badFileName), "var u = \"/*\";\nvar r = new Random();\n/* end */");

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

    // Removes block and line comments in ONE left-to-right pass, so words inside comments are not counted.
    // One pass is required: removing block comments first would let a "/*" inside a line comment start a
    // block that swallows real code up to the next "*/". String and char literals are matched in the same
    // pass and kept, so a "/*" or "//" inside a string cannot start a comment either.
    // shortcut: raw string literals (three quotes) and quotes inside interpolation braces are not understood;
    // the rules code has neither, so upgrade the scanner if it ever does.
    private static string RemoveComments(string code)
    {
        var pattern = string.Join("|", verbatimStringPattern, stringPattern, charPattern, lineCommentPattern, blockCommentPattern);
        return Regex.Replace(code, pattern, KeepLiteralsDropComments);
    }

    // A match that starts like a comment is dropped; a literal match is kept as it is.
    private static string KeepLiteralsDropComments(Match match)
    {
        var isComment = match.Value.StartsWith(lineCommentStart) || match.Value.StartsWith(blockCommentStart);
        return isComment ? "" : match.Value;
    }
}
