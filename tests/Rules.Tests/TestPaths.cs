using Xunit;

namespace Academy.Rules.Tests;

/// <summary>
/// Finds files in the repository for the guard tests.
/// </summary>
internal static class TestPaths
{
    private const string solutionFileName = "GoldenFleece.slnx";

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
}
