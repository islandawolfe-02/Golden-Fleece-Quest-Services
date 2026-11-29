using System.Text.RegularExpressions;

namespace Academy.Contract.Tests;

/// <summary>
/// Reads the endpoint tables of docs/api-endpoints.md. A table row counts when its second column is `METHOD /path` (the format
/// of the existing tables; plan-architect keeps that format). The headings decide which service a table belongs to.
/// Expected answers are read from the document, never from the code under test.
/// </summary>
internal static class DocumentedEndpoints
{
    internal const string GameApi = "game-api";
    internal const string SessionStore = "session-store";
    internal const string Hint = "hint";

    // Column numbers after splitting a row at its pipes (column 0 is the empty text before the first pipe).
    private const int methodAndPathColumn = 2;
    private const int successColumn = 5;
    private const int errorsColumn = 6;
    private const int minimumColumns = 7;

    // The start of the heading of each table, and the service it describes. A heading that is not listed ends the section.
    private static readonly (string HeadingStart, string Service)[] sections =
    [
        ("## S1.", GameApi),
        ("### P2a-built", SessionStore),
        ("### P2a.", SessionStore),
        ("### P2b", Hint),
    ];

    // A cell like `GET /api/boards/{id}`.
    private static readonly Regex methodAndPath = new(@"^`(GET|POST|PUT|PATCH|DELETE) (/\S*)`$");

    // A pipe that is not escaped with a backslash (the tables write \| inside a cell).
    private static readonly Regex unescapedPipe = new(@"(?<!\\)\|");

    // The success column starts with its status code, for example "200, the Board" or "201, headers".
    private static readonly Regex leadingStatus = new(@"^\W*(\d{3})\b");

    // The errors column names each status with its code in backticks, for example "404 `NOT_FOUND`" or "**412 `STALE_VERSION`**".
    private static readonly Regex statusWithCode = new(@"\b(\d{3}) `[A-Z_]+`");

    /// <summary>The endpoints the document lists for one service (the same method and path in two tables are merged).</summary>
    internal static IReadOnlyList<Endpoint> ForService(string service)
    {
        var found = new Dictionary<string, (string Method, string Path, HashSet<int> Statuses)>();
        var currentService = "";
        foreach (var line in File.ReadAllLines(RepositoryFiles.ApiEndpointsFile()))
        {
            if (line.StartsWith('#'))
            {
                currentService = ServiceOfHeading(line);
                continue;
            }

            if (currentService != service || !line.StartsWith('|'))
            {
                continue;
            }

            var cells = unescapedPipe.Split(line);
            if (cells.Length < minimumColumns)
            {
                continue;
            }

            var match = methodAndPath.Match(cells[methodAndPathColumn].Trim());
            if (!match.Success)
            {
                continue;
            }

            var key = match.Groups[1].Value + " " + match.Groups[2].Value;
            if (!found.ContainsKey(key))
            {
                found[key] = (match.Groups[1].Value, match.Groups[2].Value, new HashSet<int>());
            }

            AddStatuses(found[key].Statuses, cells[successColumn], cells[errorsColumn]);
        }

        return found.Values.Select(row => new Endpoint(row.Method, row.Path, row.Statuses)).ToList();
    }

    private static string ServiceOfHeading(string heading)
    {
        foreach (var (headingStart, service) in sections)
        {
            if (heading.StartsWith(headingStart, StringComparison.Ordinal))
            {
                return service;
            }
        }

        return "";
    }

    private static void AddStatuses(HashSet<int> statuses, string successCell, string errorsCell)
    {
        var success = leadingStatus.Match(successCell.Trim());
        if (success.Success)
        {
            statuses.Add(int.Parse(success.Groups[1].Value));
        }

        foreach (Match error in statusWithCode.Matches(errorsCell))
        {
            statuses.Add(int.Parse(error.Groups[1].Value));
        }
    }
}
