using Xunit;

namespace Academy.Rules.Tests;

/// <summary>
/// Guards the style gate in .editorconfig with an ALLOWLIST: only the section headers and the key = value
/// pairs named below may exist, so any other way of weakening a rule fails without having to be listed.
/// </summary>
public class ExemptionListTests
{
    private const string editorConfigFileName = ".editorconfig";
    private const char sectionStart = '[';
    private const char sectionEnd = ']';
    private const char groupStart = '{';
    private const char groupEnd = '}';
    private const char groupSeparator = ',';
    private const char pairSeparator = '=';

    // Where the lines before the first [header] belong.
    private const string preambleHeader = "";

    // A comment starts at the first of these characters and runs to the end of the line.
    private static readonly char[] commentStarts = { '#', ';' };

    // The only hand-written keys an exemption section may hold (switch off braces and naming for that file).
    private static readonly string[] exemptionPairs =
    {
        "dotnet_diagnostic.ide0011.severity=none",
        "dotnet_diagnostic.ide1006.severity=none",
    };

    // The supplied files exempted from the style rules, one section each, named by exact path.
    private static readonly string[] exemptionHeaders =
    {
        "src/Rules/{Models,Rules}.cs",
        "src/GameApi/{Contracts,GameDb,HintClient,MemoryStore,Plumbing,Program,Registrations,Routes,SqliteStore,Telemetry,TracedMemoryStore}.cs",
        "tests/HttpRunner/{FixtureSupport,Program}.cs",
        "tests/Rules.Tests/FixtureParityTests.cs",
    };

    // EF Core writes every new migration, so it is marked generated and cannot be hand-fixed.
    private const string generatedMigrationsHeader = "src/GameApi/Migrations/*.cs";
    private static readonly string[] generatedPairs = { "generated_code=true" };

    private static readonly string[] preamblePairs = { "root=true" };

    private static readonly string[] allFilesPairs =
    {
        "charset=utf-8",
        "end_of_line=lf",
        "insert_final_newline=true",
    };

    // The lines in [*.cs] that switch the gate ON. The allowlist only stops extra lines, so each of these must also be PRESENT.
    private static readonly string[] enforcingPairs =
    {
        "csharp_prefer_braces=true:error",
        "dotnet_diagnostic.ide0011.severity=error",
        "dotnet_diagnostic.ide1006.severity=error",
        "dotnet_naming_rule.interfaces_start_with_i.severity=error",
        "dotnet_naming_rule.types_and_members_are_pascal.severity=error",
        "dotnet_naming_rule.private_fields_are_camel.severity=error",
    };

    private const string csharpHeader = "*.cs";

    private static readonly string[] nonCSharpPairs = { "indent_style=space", "indent_size=2" };

    // The global C# rules: these are the checks themselves, so each pair is written out in full.
    private static readonly string[] csharpPairs =
    {
        "indent_style=space",
        "indent_size=4",
        "csharp_prefer_braces=true:error",
        "dotnet_diagnostic.ide0011.severity=error",
        "dotnet_diagnostic.ide1006.severity=error",
        "dotnet_naming_symbols.interface_symbols.applicable_kinds=interface",
        "dotnet_naming_style.interface_style.required_prefix=i",
        "dotnet_naming_style.interface_style.capitalization=pascal_case",
        "dotnet_naming_rule.interfaces_start_with_i.symbols=interface_symbols",
        "dotnet_naming_rule.interfaces_start_with_i.style=interface_style",
        "dotnet_naming_rule.interfaces_start_with_i.severity=error",
        "dotnet_naming_symbols.type_and_member_symbols.applicable_kinds=class, struct, enum, property, method, event",
        "dotnet_naming_style.pascal_style.capitalization=pascal_case",
        "dotnet_naming_rule.types_and_members_are_pascal.symbols=type_and_member_symbols",
        "dotnet_naming_rule.types_and_members_are_pascal.style=pascal_style",
        "dotnet_naming_rule.types_and_members_are_pascal.severity=error",
        "dotnet_naming_symbols.private_field_symbols.applicable_kinds=field",
        "dotnet_naming_symbols.private_field_symbols.applicable_accessibilities=private",
        "dotnet_naming_symbols.private_field_symbols.required_modifiers=",
        "dotnet_naming_style.camel_style.capitalization=camel_case",
        "dotnet_naming_rule.private_fields_are_camel.symbols=private_field_symbols",
        "dotnet_naming_rule.private_fields_are_camel.style=camel_style",
        "dotnet_naming_rule.private_fields_are_camel.severity=error",
    };

    // Header -> the exact pairs it may hold. A header not in this table is not allowed at all.
    private static Dictionary<string, string[]> BuildAllowedSections()
    {
        var allowed = new Dictionary<string, string[]>
        {
            [preambleHeader] = preamblePairs,
            ["*"] = allFilesPairs,
            ["*.cs"] = csharpPairs,
            ["*.{json,yml,yaml,csproj,props,slnx,md}"] = nonCSharpPairs,
            [generatedMigrationsHeader] = generatedPairs,
        };
        foreach (var header in exemptionHeaders)
        {
            allowed[header] = exemptionPairs;
        }

        return allowed;
    }

    // Drops a trailing comment, so "severity = none # why" is read as "severity = none".
    // shortcut: this treats # and ; as a comment anywhere in a line and lower-cases every value; Roslyn only treats a
    // line that STARTS with # or ; as a comment and keeps case-sensitive values (such as the I prefix). Upgrade if a rule needs one.
    private static string RemoveComment(string line)
    {
        var commentAt = line.IndexOfAny(commentStarts);
        return commentAt < 0 ? line : line.Substring(0, commentAt);
    }

    // "Key = Value" becomes "key=value": spaces around both sides removed, lower case.
    private static string NormalisePair(string text)
    {
        var separatorAt = text.IndexOf(pairSeparator);
        if (separatorAt < 0)
        {
            return text.ToLowerInvariant();
        }

        var key = text.Substring(0, separatorAt).Trim();
        var value = text.Substring(separatorAt + 1).Trim();
        return (key + pairSeparator + value).ToLowerInvariant();
    }

    // Lists every header or key = value line that is not on the allowlist. An empty list means the file is clean.
    private static List<string> FindProblems(string[] lines)
    {
        var allowedSections = BuildAllowedSections();
        var problems = new List<string>();
        var header = preambleHeader;
        foreach (var line in lines)
        {
            var text = RemoveComment(line).Trim();
            if (text.Length == 0)
            {
                continue;
            }

            if (text.StartsWith(sectionStart) && text.EndsWith(sectionEnd))
            {
                header = text.Substring(1, text.Length - 2);
                if (!allowedSections.ContainsKey(header))
                {
                    problems.Add("header not allowed: " + header);
                }

                continue;
            }

            var isAllowed = allowedSections.TryGetValue(header, out var pairs)
                && Array.IndexOf(pairs, NormalisePair(text)) >= 0;
            if (!isAllowed)
            {
                problems.Add("[" + header + "] line not allowed: " + text);
            }
        }

        return problems;
    }

    // Lists every enforcing pair that is missing from the [*.cs] section. An empty list means the gate is fully on.
    private static List<string> FindMissingEnforcingPairs(string[] lines)
    {
        var found = new List<string>();
        var header = preambleHeader;
        foreach (var line in lines)
        {
            var text = RemoveComment(line).Trim();
            if (text.StartsWith(sectionStart) && text.EndsWith(sectionEnd))
            {
                header = text.Substring(1, text.Length - 2);
            }
            else if (header == csharpHeader)
            {
                found.Add(NormalisePair(text));
            }
        }

        var missing = new List<string>();
        foreach (var pair in enforcingPairs)
        {
            if (!found.Contains(pair))
            {
                missing.Add(pair);
            }
        }

        return missing;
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
    public void The_real_editorconfig_passes_the_allowlist()
    {
        // Arrange
        var lines = File.ReadAllLines(Path.Combine(TestPaths.FindRepositoryRoot(), editorConfigFileName));

        // Act
        var problems = FindProblems(lines);

        // Assert
        Assert.Empty(problems);
    }

    [Fact]
    public void The_real_editorconfig_has_every_enforcing_line()
    {
        // Arrange
        var lines = File.ReadAllLines(Path.Combine(TestPaths.FindRepositoryRoot(), editorConfigFileName));

        // Act
        var missing = FindMissingEnforcingPairs(lines);

        // Assert
        Assert.Empty(missing);
    }

    [Theory]
    [InlineData("csharp_prefer_braces=true:error")]
    [InlineData("dotnet_diagnostic.ide0011.severity=error")]
    [InlineData("dotnet_diagnostic.ide1006.severity=error")]
    [InlineData("dotnet_naming_rule.interfaces_start_with_i.severity=error")]
    [InlineData("dotnet_naming_rule.types_and_members_are_pascal.severity=error")]
    [InlineData("dotnet_naming_rule.private_fields_are_camel.severity=error")]
    public void A_cs_section_missing_an_enforcing_line_is_reported(string removed)
    {
        // Arrange
        var lines = new List<string> { sectionStart + csharpHeader + sectionEnd };
        foreach (var pair in csharpPairs)
        {
            if (pair != removed)
            {
                lines.Add(pair);
            }
        }

        // Act
        var missing = FindMissingEnforcingPairs(lines.ToArray());

        // Assert
        Assert.Equal(new[] { removed }, missing);
    }

    [Fact]
    public void An_enforcing_line_under_another_header_does_not_count()
    {
        // Arrange: the braces rule sits in an exemption section, not in [*.cs].
        const string braces = "csharp_prefer_braces=true:error";
        var lines = new List<string> { sectionStart + csharpHeader + sectionEnd };
        foreach (var pair in csharpPairs)
        {
            if (pair != braces)
            {
                lines.Add(pair);
            }
        }

        lines.Add("[src/Rules/{Models,Rules}.cs]");
        lines.Add(braces);

        // Act
        var missing = FindMissingEnforcingPairs(lines.ToArray());

        // Assert
        Assert.Equal(new[] { braces }, missing);
    }

    // shortcut: this checks the exemptionHeaders array above, not the headers read from the file (a header in the file but missing here fails the allowlist test; the reverse is not checked); upgrade if they drift.
    [Fact]
    public void Every_exempted_file_exists()
    {
        // Arrange
        var root = TestPaths.FindRepositoryRoot();
        var missing = new List<string>();

        // Act
        foreach (var header in exemptionHeaders)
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

    [Theory]
    [InlineData("[src/Rules/{Models,Rules}.cs]", "dotnet_diagnostic.IDE0011.severity = hidden")]
    [InlineData("[src/Rules/{Models,Rules}.cs]", "dotnet_diagnostic.IDE1006.severity = default")]
    [InlineData("[src/Rules/{Models,Rules}.cs]", "dotnet_analyzer_diagnostic.severity = none")]
    [InlineData("[src/Rules/{Models,Rules}.cs]", "csharp_prefer_braces = false")]
    [InlineData("[*.cs]", "dotnet_diagnostic.IDE0011.severity = none # temp")]
    [InlineData("[*.cs]", "csharp_prefer_braces = when_multiline")]
    [InlineData("[*.cs]", "dotnet_analyzer_diagnostic.category-Style.severity = suggestion")]
    [InlineData("[src/GameApi/Migrations/*.cs]", "dotnet_diagnostic.IDE0011.severity = none")]
    [InlineData("[src/GameApi/Migrations/*.cs]", "csharp_prefer_braces = false")]
    public void A_line_that_is_not_on_the_allowlist_is_rejected(string header, string line)
    {
        // Arrange
        var lines = new[] { header, line };

        // Act
        var problems = FindProblems(lines);

        // Assert
        Assert.NotEmpty(problems);
    }

    [Theory]
    [InlineData("src/Models/Extra.cs")]
    [InlineData("src/**/*.cs")]
    [InlineData("src/GameApi/Migrations/**/*.cs")]
    [InlineData("src/GameApi/Migrations/../Rules/*.cs")]
    [InlineData("src/Rules/*.cs")]
    public void A_header_that_is_not_on_the_allowlist_is_rejected(string header)
    {
        // Arrange
        var lines = new[] { "[" + header + "]", "generated_code = true" };

        // Act
        var problems = FindProblems(lines);

        // Assert
        Assert.NotEmpty(problems);
    }

    [Fact]
    public void An_exact_allowed_line_with_spaces_comments_and_upper_case_is_accepted()
    {
        // Arrange
        var lines = new[]
        {
            "[src/Rules/{Models,Rules}.cs]  # supplied",
            "  DOTNET_DIAGNOSTIC.IDE0011.Severity   =   None   ; why",
        };

        // Act
        var problems = FindProblems(lines);

        // Assert
        Assert.Empty(problems);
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
