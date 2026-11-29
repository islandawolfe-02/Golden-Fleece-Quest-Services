using System.Diagnostics;
using Xunit;
using Xunit.Abstractions;

namespace Academy.Rules.Tests;

/// <summary>
/// Step 14a: generated Python byte-code (__pycache__ and .pyc files) must never be committed. The ignore rules are checked
/// always; the list of tracked files is checked whenever the repository has its history next to the tests (a copy made
/// without .git, as the Linux-disk test run uses, has nothing to list).
/// </summary>
public class RepositoryHygieneTests(ITestOutputHelper output)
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

    [Theory]
    [InlineData("true", null, true)]
    [InlineData("true", "yes", false)]
    [InlineData("false", null, false)]
    [InlineData(null, null, false)]
    public void Missing_history_is_a_failure_only_in_ci_and_not_for_the_history_free_copy(string? ci, string? historyNotCopied, bool expectedFailure)
    {
        // Act
        var failure = MissingHistoryIsAFailure(ci, historyNotCopied);

        // Assert
        Assert.Equal(expectedFailure, failure);
    }

    [Fact]
    public void No_tracked_file_is_python_byte_code()
    {
        // Arrange
        var root = TestPaths.FindRepositoryRoot();
        // .git is a folder in a normal clone and a file in a worktree or a submodule.
        var gitPath = Path.Combine(root, ".git");
        if (!Directory.Exists(gitPath) && !File.Exists(gitPath))
        {
            SkipOrFail("there is no .git next to the tests");
            return;
        }

        // Act
        var tracked = RunGit(root, "ls-files");
        if (tracked is null)
        {
            SkipOrFail("git is not installed");
            return;
        }

        // Assert
        var byteCode = tracked.Where(path => path.EndsWith(".pyc", StringComparison.Ordinal)).ToList();
        Assert.True(byteCode.Count == 0, "tracked byte-code files: " + string.Join(", ", byteCode));
    }

    // Step 20b. Each pattern is built from two halves, so this file never matches its own scan.
    // A path with a user name in it: a Windows profile folder, a WSL mount of one, or a Linux home folder. A placeholder such as
    // <user> starts with a "<", so it does not match.
    private static readonly string[] localIdentityPatterns =
    [
        @"[A-Za-z]:[\\/]+Us" + @"ers[\\/]+[^\\/<\s]",
        @"/mnt/[a-z]/Us" + @"ers/[^/<\s]",
        "/ho" + @"me/[^/<\s]+/",
    ];

    // Names of the tools that built this repository; they belong in no tracked file.
    private static readonly string[] buildToolPatterns =
    [
        "plan-arch" + "itect",
        "backend-co" + "der",
        "frontend-co" + "der",
        "gitops-co" + "der",
        "checklist-kee" + "per",
        "acceptance-chec" + "ker",
        "resume-kee" + "per",
        "cla" + "ude",
        "anthro" + "pic",
    ];

    [Fact]
    public void No_tracked_text_file_holds_a_local_user_path()
    {
        // Arrange and Act
        var found = FindInTrackedTextFiles(localIdentityPatterns);

        // Assert
        Assert.True(found.Count == 0, "local user paths in: " + string.Join(", ", found));
    }

    [Fact]
    public void No_tracked_text_file_names_a_build_tool()
    {
        // Arrange and Act
        var found = FindInTrackedTextFiles(buildToolPatterns);

        // Assert
        Assert.True(found.Count == 0, "build tool names in: " + string.Join(", ", found));
    }

    // The tracked files (not binary ones) whose text matches one of the patterns, as "path (first match)". Empty when the check cannot run.
    private List<string> FindInTrackedTextFiles(string[] patterns)
    {
        var found = new List<string>();
        var root = TestPaths.FindRepositoryRoot();
        var gitPath = Path.Combine(root, ".git");
        if (!Directory.Exists(gitPath) && !File.Exists(gitPath))
        {
            SkipOrFail("there is no .git next to the tests");
            return found;
        }

        var tracked = RunGit(root, "ls-files");
        if (tracked is null)
        {
            SkipOrFail("git is not installed");
            return found;
        }

        foreach (var relativePath in tracked)
        {
            var bytes = File.ReadAllBytes(Path.Combine(root, relativePath));
            if (Array.IndexOf(bytes, (byte)0) >= 0)
            {
                continue; // a binary file
            }

            var text = System.Text.Encoding.UTF8.GetString(bytes);
            foreach (var pattern in patterns)
            {
                var match = System.Text.RegularExpressions.Regex.Match(text, pattern, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (match.Success)
                {
                    found.Add(relativePath + " (" + match.Value + ")");
                    break;
                }
            }
        }

        return found;
    }

    // The check cannot run: in CI that is a failure (a skipped control must not read as a pass); elsewhere the skip is printed.
    internal static bool MissingHistoryIsAFailure(string? ciSetting, string? historyNotCopiedSetting)
    {
        return ciSetting == "true" && historyNotCopiedSetting != "yes";
    }

    private void SkipOrFail(string reason)
    {
        var failure = MissingHistoryIsAFailure(Environment.GetEnvironmentVariable("CI"), Environment.GetEnvironmentVariable("GFQ_HISTORY_NOT_COPIED"));
        Assert.False(failure, "the tracked-file check cannot run in CI: " + reason);
        output.WriteLine("SKIPPED (not checked): the tracked-file check did not run because " + reason + ".");
    }

    // The lines git prints for one command (a plain list of tracked paths), or null when git is not installed (the check is skipped).
    private static List<string>? RunGit(string folder, string arguments)
    {
        var start = new ProcessStartInfo("git", arguments)
        {
            WorkingDirectory = folder,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        Process process;
        try
        {
            process = Process.Start(start)!;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null;
        }

        using (process)
        {
            // Both streams are read, so a chatty git cannot fill the pipe and hang.
            var errorText = process.StandardError.ReadToEndAsync();
            var lines = new List<string>();
            while (process.StandardOutput.ReadLine() is { } line)
            {
                lines.Add(line);
            }

            process.WaitForExit();
            Assert.True(process.ExitCode == 0, "git " + arguments + " failed: " + errorText.Result);
            return lines;
        }
    }
}
