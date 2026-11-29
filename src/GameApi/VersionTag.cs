using System.Globalization;

namespace Academy.Api;

/// <summary>What an If-Match header asks for.</summary>
public enum IfMatchKind
{
    /// <summary>No If-Match header was sent: keep the supplied behaviour, no version check.</summary>
    Absent,

    /// <summary>"*": the caller accepts any version, so no version check.</summary>
    Any,

    /// <summary>A quoted version number such as "3".</summary>
    Version,

    /// <summary>Anything else; the route answers 400.</summary>
    Malformed,
}

/// <summary>The result of reading an If-Match header. Version is meaningful only when Kind is Version.</summary>
public readonly record struct IfMatch(IfMatchKind Kind, long Version = 0);

/// <summary>
/// Writes and reads the version tags of ADR-0007. Pure: no I/O, no clock. A session version n is the strong ETag "n".
/// shortcut: only one tag per header is understood (a list such as "1", "2" is malformed), upgrade when a client needs lists.
/// </summary>
public static class VersionTag
{
    private const char quote = '"';
    private const string anyVersion = "*";

    /// <summary>The ETag header value for a version: 3 becomes "3" (with the quotes).</summary>
    public static string Format(long version)
    {
        return quote + version.ToString(CultureInfo.InvariantCulture) + quote;
    }

    /// <summary>Reads the If-Match header value; null means the header was not sent.</summary>
    public static IfMatch ParseIfMatch(string? header)
    {
        if (header is null)
        {
            return new IfMatch(IfMatchKind.Absent);
        }

        // Spaces and tabs around the value are not part of it (HTTP allows them around a header value).
        header = header.Trim();
        if (header == anyVersion)
        {
            return new IfMatch(IfMatchKind.Any);
        }

        // The quotes must be there, and what is between them must be plain digits (NumberStyles.None: no sign, no spaces).
        var isQuoted = header.Length >= 3 && header[0] == quote && header[^1] == quote;
        if (isQuoted && long.TryParse(header[1..^1], NumberStyles.None, CultureInfo.InvariantCulture, out var version))
        {
            return new IfMatch(IfMatchKind.Version, version);
        }

        return new IfMatch(IfMatchKind.Malformed);
    }
}
