namespace Academy.Api.Tests;

/// <summary>One call that game-api made to the session-store: the verb, the path and the X-Request-Id it carried.</summary>
internal sealed record StoreCall(string Method, string Path, string? RequestId);

/// <summary>Passes every request on to the real (in-process) session-store and remembers what was sent.</summary>
internal sealed class RecordingHandler(HttpMessageHandler inner) : DelegatingHandler(inner)
{
    private const string requestIdHeader = "X-Request-Id";

    private readonly List<StoreCall> calls = [];

    internal IReadOnlyList<StoreCall> Calls => calls;

    /// <summary>When set, every call throws this instead of reaching the store (a store that is down or too slow).</summary>
    internal Exception? FailWith { get; set; }

    /// <summary>When true, FailWith applies only to writes (not GET), so a move can load the session and then fail to save it.</summary>
    internal bool FailOnlyWrites { get; set; }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (FailWith is not null && (!FailOnlyWrites || request.Method != HttpMethod.Get))
        {
            throw FailWith;
        }

        string? requestId = null;
        if (request.Headers.TryGetValues(requestIdHeader, out var values))
        {
            requestId = values.Single();
        }

        calls.Add(new StoreCall(request.Method.Method, request.RequestUri!.AbsolutePath, requestId));
        return base.SendAsync(request, cancellationToken);
    }
}
