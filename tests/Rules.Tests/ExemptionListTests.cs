using Xunit;

namespace Academy.Rules.Tests;

/// <summary>
/// Guards the style-gate exemption list in .editorconfig: every exempted file is named, every name exists,
/// and a wildcard is allowed only in the one generated-migrations header.
/// </summary>
public class ExemptionListTests
{
    private const string editorConfigFileName = ".editorconfig";
    private const char sectionStart = '[';
    private const char sectionEnd = ']';
    private const char groupStart = '{';
    private const char groupEnd = '}';
    private const char groupSeparator = ',';
    private const char wildcard = '*';

    // The two rules the exemptions switch off. A line is compared after removing whitespace and lowering case.
    private const string diagnosticPrefix = "dotnet_diagnostic.";
    private const string severitySuffix = ".severity=";
    private const string errorSeverity = "error";
    private static readonly string[] exemptedRuleIds = { "ide0011", "ide1006" };

    // A section with this setting holds generated code, which the IDE analyzers skip.
    private const string generatedCodeSetting = "generated_code=true";

    // The only header where a wildcard is allowed: EF Core generates every new migration there. It is
    // compared exactly, so ".." and "**" variants are rejected.
    private const string generatedMigrationsHeader = "src/GameApi/Migrations/*.cs";

    // Other ways to switch the style rules off (compared after Normalise).
    private const string bracesSettingPrefix = "csharp_prefer_braces=";
    private const string bracesOffValue = "false";
    private const string analyzerPrefix = "dotnet_analyzer_diagnostic";
    private const string analyzerSeverityMarker = ".severity=";
    private static readonly string[] weakSeverities = { "none", "silent", "suggestion" };

    // One [section] of .editorconfig, with what the test needs to know about it.
    private class EditorConfigSection
    {
        public string Header { get; set; } = "";
        public bool IsExemption { get; set; }
        public bool IsGenerated { get; set; }
    }

    // Removes all whitespace and lowers the case, so "IDE1006.Severity = None" and "ide1006.severity=none" match.
    private static string Normalise(string line)
    {
        var kept = new System.Text.StringBuilder();
        foreach (var character in line)
        {
            if (!char.IsWhiteSpace(character))
            {
                kept.Append(character);
            }
        }

        return kept.ToString().ToLowerInvariant();
    }

    // True when the line switches the braces or naming rule off: either rule set to anything other than
    // error, the braces setting set to false, or the analyzer severity set to none, silent or suggestion.
    private static bool IsExemptionLine(string normalisedLine)
    {
        if (normalisedLine.StartsWith(bracesSettingPrefix)
            && normalisedLine.Substring(bracesSettingPrefix.Length).StartsWith(bracesOffValue))
        {
            return true;
        }

        var markerAt = normalisedLine.IndexOf(analyzerSeverityMarker);
        if (normalisedLine.StartsWith(analyzerPrefix) && markerAt >= 0)
        {
            var severity = normalisedLine.Substring(markerAt + analyzerSeverityMarker.Length);
            if (Array.IndexOf(weakSeverities, severity) >= 0)
            {
                return true;
            }
        }

        foreach (var ruleId in exemptedRuleIds)
        {
            var prefix = diagnosticPrefix + ruleId + severitySuffix;
            if (normalisedLine.StartsWith(prefix) && normalisedLine.Substring(prefix.Length) != errorSeverity)
            {
                return true;
            }
        }

        return false;
    }

    // Splits the file lines into sections, noting for each whether it is an exemption or generated code.
    private static List<EditorConfigSection> ReadSections(string[] lines)
    {
        var sections = new List<EditorConfigSection>();
        foreach (var line in lines)
        {
            var text = line.Trim();
            if (text.StartsWith(sectionStart) && text.EndsWith(sectionEnd))
            {
                sections.Add(new EditorConfigSection { Header = text.Substring(1, text.Length - 2) });
                continue;
            }

            if (sections.Count == 0)
            {
                continue;
            }

            var normalised = Normalise(text);
            var current = sections[sections.Count - 1];
            if (IsExemptionLine(normalised))
            {
                current.IsExemption = true;
            }
            else if (normalised == generatedCodeSetting)
            {
                current.IsGenerated = true;
            }
        }

        return sections;
    }

    private static List<EditorConfigSection> ReadRealSections()
    {
        return ReadSections(File.ReadAllLines(Path.Combine(TestPaths.FindRepositoryRoot(), editorConfigFileName)));
    }

    // Lists the headers that break the wildcard rule: a wildcard that is not a generated section, or a
    // generated section whose header is not exactly the Migrations header.
    private static List<string> FindBadSections(List<EditorConfigSection> sections)
    {
        var bad = new List<string>();
        foreach (var section in sections)
        {
            if (!section.IsExemption && !section.IsGenerated)
            {
                continue;
            }

            var hasWildcard = section.Header.Contains(wildcard);
            if (hasWildcard && !section.IsGenerated)
            {
                bad.Add(section.Header);
            }
            else if (section.IsGenerated && section.Header != generatedMigrationsHeader)
            {
                bad.Add(section.Header);
            }
        }

        return bad;
    }

    // Turns "folder/{A,B}.cs" into "folder/A.cs" and "folder/B.cs". A header without braces is one path.
    // More than one {...} group is not supported, so it fails clearly instead of expanding wrongly.
    private static List<string> ExpandBraces(string header)
    {
        var open = header.IndexOf(groupStart);
        if (open < 0)
        {
            return new List<string> { header };
        }

        var close = header.IndexOf(groupEnd);
        var hasOneGroup = close > open
            && header.IndexOf(groupStart, open + 1) < 0
            && header.IndexOf(groupEnd, close + 1) < 0;
        if (!hasOneGroup)
        {
            throw new FormatException("Header must have exactly one {...} group: " + header);
        }

        var paths = new List<string>();
        foreach (var name in header.Substring(open + 1, close - open - 1).Split(groupSeparator))
        {
            paths.Add(header.Substring(0, open) + name + header.Substring(close + 1));
        }

        return paths;
    }

    [Fact]
    public void Exemption_list_has_at_least_one_entry()
    {
        // Arrange and Act
        var sections = ReadRealSections();

        // Assert (a parser that finds nothing would make the other tests pass for the wrong reason)
        Assert.Contains(sections, section => section.IsExemption);
    }

    [Fact]
    public void Exemption_list_uses_wildcards_only_for_generated_migrations()
    {
        // Arrange
        var sections = ReadRealSections();

        // Act
        var bad = FindBadSections(sections);

        // Assert
        Assert.Empty(bad);
    }

    [Fact]
    public void Every_exempted_file_exists()
    {
        // Arrange
        var root = TestPaths.FindRepositoryRoot();
        var missing = new List<string>();

        // Act
        foreach (var section in ReadRealSections())
        {
            if (!section.IsExemption || section.IsGenerated)
            {
                continue;
            }

            foreach (var path in ExpandBraces(section.Header))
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

    [Theory]
    [InlineData("DOTNET_DIAGNOSTIC.IDE1006.Severity = None")]
    [InlineData("dotnet_diagnostic.IDE0011.severity=warning")]
    [InlineData("  dotnet_diagnostic.ide1006.severity   =   suggestion")]
    public void Any_severity_other_than_error_makes_a_section_an_exemption(string line)
    {
        // Arrange
        var lines = new[] { "[src/A.cs]", line };

        // Act
        var sections = ReadSections(lines);

        // Assert
        Assert.True(sections[0].IsExemption);
    }

    [Fact]
    public void Error_severity_does_not_make_a_section_an_exemption()
    {
        // Arrange
        var lines = new[] { "[*.cs]", "dotnet_diagnostic.IDE1006.severity = error" };

        // Act
        var sections = ReadSections(lines);

        // Assert
        Assert.False(sections[0].IsExemption);
    }

    [Fact]
    public void A_wildcard_exemption_that_is_not_generated_code_is_rejected()
    {
        // Arrange
        var lines = new[] { "[src/**/*.cs]", "dotnet_diagnostic.IDE0011.severity = none" };

        // Act
        var bad = FindBadSections(ReadSections(lines));

        // Assert
        Assert.Equal(new[] { "src/**/*.cs" }, bad);
    }

    [Fact]
    public void A_generated_section_outside_the_migrations_folder_is_rejected()
    {
        // Arrange
        var lines = new[] { "[src/Rules/*.cs]", "generated_code = true" };

        // Act
        var bad = FindBadSections(ReadSections(lines));

        // Assert
        Assert.Equal(new[] { "src/Rules/*.cs" }, bad);
    }

    [Theory]
    [InlineData("src/GameApi/Migrations/**/*.cs")]
    [InlineData("src/GameApi/Migrations/../Rules/*.cs")]
    [InlineData("src/GameApi/Migrations/*.designer.cs")]
    [InlineData("src/GameApi/Migrations/")]
    public void A_generated_section_that_is_not_the_exact_migrations_header_is_rejected(string header)
    {
        // Arrange
        var lines = new[] { "[" + header + "]", "generated_code = true" };

        // Act
        var bad = FindBadSections(ReadSections(lines));

        // Assert
        Assert.Equal(new[] { header }, bad);
    }

    [Theory]
    [InlineData("csharp_prefer_braces = false")]
    [InlineData("csharp_prefer_braces = false:suggestion")]
    [InlineData("dotnet_analyzer_diagnostic.severity = none")]
    [InlineData("dotnet_analyzer_diagnostic.category-Style.severity = suggestion")]
    [InlineData("dotnet_analyzer_diagnostic.severity = silent")]
    public void Switching_off_the_braces_setting_or_all_analyzers_makes_a_section_an_exemption(string line)
    {
        // Arrange
        var lines = new[] { "[src/A.cs]", line };

        // Act
        var sections = ReadSections(lines);

        // Assert
        Assert.True(sections[0].IsExemption);
    }

    [Fact]
    public void Keeping_the_braces_setting_on_does_not_make_a_section_an_exemption()
    {
        // Arrange
        var lines = new[] { "[*.cs]", "csharp_prefer_braces = true:error", "dotnet_analyzer_diagnostic.severity = warning" };

        // Act
        var sections = ReadSections(lines);

        // Assert
        Assert.False(sections[0].IsExemption);
    }

    [Fact]
    public void A_generated_wildcard_section_in_the_migrations_folder_is_accepted()
    {
        // Arrange
        var lines = new[] { "[src/GameApi/Migrations/*.cs]", "generated_code = true" };

        // Act
        var bad = FindBadSections(ReadSections(lines));

        // Assert
        Assert.Empty(bad);
    }

    [Fact]
    public void A_header_with_two_brace_groups_fails_clearly()
    {
        // Arrange
        var header = "src/{A,B}/{C,D}.cs";

        // Act and Assert
        Assert.Throws<FormatException>(() => ExpandBraces(header));
    }
}
