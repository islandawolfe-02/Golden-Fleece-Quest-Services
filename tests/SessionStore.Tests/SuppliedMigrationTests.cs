using System.Security.Cryptography;
using Xunit;

namespace Academy.SessionStore.Tests;

/// <summary>
/// The supplied migration M1 is never edited (expand-only rule, ADR 0013). Its two files are compared with the
/// SHA-256 values recorded at import (LF line endings, evidence/step-00-supplied-hashes.txt).
/// </summary>
public class SuppliedMigrationTests
{
    private const string solutionFileName = "GoldenFleece.slnx";
    private const string hashFile = "evidence/step-00-supplied-hashes.txt";
    private const string lfSectionMarker = "# B)";
    private const string migrationsFolder = "src/SessionStore/Migrations";

    private static string FindRepositoryRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, solutionFileName)))
        {
            folder = folder.Parent;
        }

        Assert.NotNull(folder);
        return folder.FullName;
    }

    // The recorded LF hashes: the lines after the "# B)" heading, as file name -> hash.
    private static Dictionary<string, string> ReadRecordedLfHashes(string root)
    {
        var hashes = new Dictionary<string, string>();
        var inLfSection = false;
        foreach (var line in File.ReadAllLines(Path.Combine(root, hashFile)))
        {
            if (line.StartsWith(lfSectionMarker))
            {
                inLfSection = true;
                continue;
            }

            if (!inLfSection || line.StartsWith('#') || string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            var parts = line.Split("  ");
            hashes[Path.GetFileName(parts[1])] = parts[0];
        }

        return hashes;
    }

    [Fact]
    public void Supplied_migration_files_are_unchanged()
    {
        // Arrange
        var root = FindRepositoryRoot();
        var recorded = ReadRecordedLfHashes(root);

        // Act and Assert: exactly the two supplied files are recorded, and each still has its recorded hash.
        Assert.Equal(2, recorded.Count);
        foreach (var pair in recorded)
        {
            var bytes = File.ReadAllBytes(Path.Combine(root, migrationsFolder, pair.Key));
            Assert.Equal(pair.Value, Convert.ToHexStringLower(SHA256.HashData(bytes)));
        }
    }
}
