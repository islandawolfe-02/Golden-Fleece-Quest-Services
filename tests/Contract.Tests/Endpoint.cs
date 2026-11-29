namespace Academy.Contract.Tests;

/// <summary>One endpoint of a service: the HTTP method in capitals, the path template and the status codes it can answer.</summary>
internal sealed record Endpoint(string Method, string Path, IReadOnlySet<int> Statuses);
