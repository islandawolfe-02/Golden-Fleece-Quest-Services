namespace Academy.Contract.Tests;

/// <summary>Finds files of the repository from a test (the tests run from a build folder, so the path is searched upwards).</summary>
internal static class RepositoryFiles
{
    private const string solutionFileName = "GoldenFleece.slnx";
    private const string apiEndpointsRelativePath = "docs/api-endpoints.md";
    private const string fallbackBoardRelativePath = "boards/fallback-7x7.json";

    internal static string ApiEndpointsFile()
    {
        return Path.Combine(RepositoryRoot(), apiEndpointsRelativePath);
    }

    internal static string FallbackBoardFile()
    {
        return Path.Combine(RepositoryRoot(), fallbackBoardRelativePath);
    }

    private static string RepositoryRoot()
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

        return folder.FullName;
    }
}
