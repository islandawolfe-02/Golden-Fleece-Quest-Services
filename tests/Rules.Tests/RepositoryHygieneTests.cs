using System.Diagnostics;
using Xunit;

namespace Academy.Rules.Tests;

/// <summary>
/// Step 14a: generated Python byte-code (__pycache__ and .pyc files) must never be committed. The ignore rules are checked
/// always; the list of tracked files is checked whenever the repository has its history next to the tests (a copy made
/// without .git, as the Linux-disk test run uses, has nothing to list).
/// </summary>
public class RepositoryHygieneTests
{
    private static readonly string[] requiredIgnoreLines = ["__pycache__/", "*.pyc"];

    [Fact]
    public void Gitignore_lists_python_byte_code()
    {
        // Arrange
        var root = TestPaths.FindRepositoryRoot();

        // Act
        var lines = File.ReadAllLines(Path.Combine(root, ".gitignore")).Select(line => line.Trim()).ToList();

        // Assert
        foreach (var required in requiredIgnoreLines)
        {
            Assert.Contains(required, lines);
        }
    }

    [Fact]
    public void No_tracked_file_is_python_byte_code()
    {
        // Arrange
        var root = TestPaths.FindRepositoryRoot();
        if (!Directory.Exists(Path.Combine(root, ".git")))
        {
            return;
        }

        // Act
        var tracked = RunGit(root, "ls-files");

        // Assert
        var byteCode = tracked.Where(path => path.EndsWith(".pyc", StringComparison.Ordinal)).ToList();
        Assert.True(byteCode.Count == 0, "tracked byte-code files: " + string.Join(", ", byteCode));
    }

    // The lines git prints for one command (a plain list of tracked paths).
    private static List<string> RunGit(string folder, string arguments)
    {
        var start = new ProcessStartInfo("git", arguments)
        {
            WorkingDirectory = folder,
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };
        using var process = Process.Start(start)!;
        var lines = new List<string>();
        while (process.StandardOutput.ReadLine() is { } line)
        {
            lines.Add(line);
        }

        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
        return lines;
    }
}
