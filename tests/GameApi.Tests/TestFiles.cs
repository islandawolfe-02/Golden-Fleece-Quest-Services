namespace Academy.Api.Tests;

/// <summary>Finds files of the repository from a test (the tests run from a build folder, so the path is searched upwards).</summary>
internal static class TestFiles
{
    private const string solutionFileName = "GoldenFleece.slnx";
    private const string fallbackFileRelativePath = "boards/fallback-7x7.json";

    internal static string RealFallbackBoardFile()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, solutionFileName)))
        {
            folder = folder.Parent;
        }

        if (folder is null)
        {
            throw new InvalidOperationException($"{solutionFileName} was not found above {AppContext.BaseDirectory}.");
        }

        return Path.Combine(folder.FullName, fallbackFileRelativePath);
    }
}
