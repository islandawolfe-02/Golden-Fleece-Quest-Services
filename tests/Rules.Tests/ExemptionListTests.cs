using Xunit;

namespace Academy.Rules.Tests;

/// <summary>
/// Guards the style-gate exemption list in .editorconfig: every exempted file is named, and every name exists.
/// </summary>
public class ExemptionListTests
{
    // An exemption section switches the braces rule off; this line is how the test recognises one.
    private const string exemptionMarker = "IDE0011.severity = none";

    // Returns the header (the text between [ and ]) of every exemption section.
    private static List<string> ReadExemptionHeaders()
    {
        var lines = File.ReadAllLines(Path.Combine(RulesGuardTests.FindRepositoryRoot(), ".editorconfig"));
        var headers = new List<string>();
        var currentHeader = "";
        foreach (var line in lines)
        {
            var text = line.Trim();
            if (text.StartsWith('[') && text.EndsWith(']'))
            {
                currentHeader = text.Substring(1, text.Length - 2);
            }
            else if (text == "dotnet_diagnostic." + exemptionMarker)
            {
                headers.Add(currentHeader);
            }
        }

        return headers;
    }

    // Turns "folder/{A,B}.cs" into "folder/A.cs" and "folder/B.cs". A header without braces is one path.
    private static List<string> ExpandBraces(string header)
    {
        var open = header.IndexOf('{');
        if (open < 0)
        {
            return new List<string> { header };
        }

        var close = header.IndexOf('}');
        var paths = new List<string>();
        foreach (var name in header.Substring(open + 1, close - open - 1).Split(','))
        {
            paths.Add(header.Substring(0, open) + name + header.Substring(close + 1));
        }

        return paths;
    }

    [Fact]
    public void Exemption_list_has_at_least_one_entry()
    {
        // Arrange and Act
        var headers = ReadExemptionHeaders();

        // Assert (a parser that finds nothing would make the other tests pass for the wrong reason)
        Assert.NotEmpty(headers);
    }

    [Fact]
    public void Exemption_list_names_files_and_uses_no_wildcards()
    {
        // Arrange
        var headers = ReadExemptionHeaders();

        // Act
        var wildcards = headers.Where(header => header.Contains('*')).ToList();

        // Assert
        Assert.Empty(wildcards);
    }

    [Fact]
    public void Every_exempted_file_exists()
    {
        // Arrange
        var root = RulesGuardTests.FindRepositoryRoot();
        var missing = new List<string>();

        // Act
        foreach (var header in ReadExemptionHeaders())
        {
            foreach (var path in ExpandBraces(header))
            {
                if (!File.Exists(Path.Combine(root, path)))
                {
                    missing.Add(path);
                }
            }
        }

        // Assert
        Assert.Empty(missing);
    }

    
}
