using Xunit;

namespace Academy.Rules.Tests;

/// <summary>
/// Guards the style-gate exemption list in .editorconfig: every exempted file is named, every name exists,
/// and wildcards are allowed only for generated migrations.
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

    // The only folder where a wildcard is allowed: EF Core generates every new migration there.
    private const string migrationsFolder = "src/GameApi/Migrations/";

    // One [section] of .editorconfig, with what the test needs to know about it.
    private class EditorConfigSection
    {
        public string Header = "";
        public bool IsExemption;
        public bool IsGenerated;
    }

    // Removes all whitespace and lowers the case, so "IDE1006.Severity = None" and "ide1006.severity=none" match.
    private static string Normalise(string line)
    {
        return string.Concat(line.Where(character => !char.IsWhiteSpace(character))).ToLowerInvariant();
    }

    // True when the line sets the braces or naming rule to anything other than error.
    private static bool IsExemptionLine(string normalisedLine)
    {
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
        return ReadSections(File.ReadAllLines(Path.Combine(RulesGuardTests.FindRepositoryRoot(), editorConfigFileName)));
    }

    // Lists the headers that break the wildcard rule: a wildcard that is not a generated section, or a
    // generated section outside the Migrations folder.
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
            else if (section.IsGenerated && !section.Header.StartsWith(migrationsFolder))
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
        var exemptions = ReadRealSections().Where(section => section.IsExemption).ToList();

        // Assert (a parser that finds nothing would make the other tests pass for the wrong reason)
        Assert.NotEmpty(exemptions);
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
        var root = RulesGuardTests.FindRepositoryRoot();
        var missing = new List<string>();

        // Act
        foreach (var section in ReadRealSections())
        {
            if (!section.IsExemption || section.Header.Contains(wildcard))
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
