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

    /// <summary>Runs once, just before the next write is sent: lets a test make another writer (a second game-api instance) save first.</summary>
    internal Func<Task>? BeforeNextWrite { get; set; }

    /// <summary>Every request that arrived, also the ones that were answered with a failure (the store itself may never have seen them).</summary>
    internal int Attempts { get; private set; }

    /// <summary>The number of next reads (GET) that are answered with 503 instead of reaching the store (a store that is starting up).</summary>
    internal int ReadsToAnswerWith503 { get; set; }

    /// <summary>The number of next writes that are answered with the store's own "busy" 503 (the database lock wait ran out, nothing written).</summary>
    internal int WritesToAnswerWithStoreBusy { get; set; }

    /// <summary>The message of that busy answer: the store's real text by default (written out here, not read from the store code), so a test can send another one.</summary>
    internal string StoreBusyMessage { get; set; } = "The database is busy; nothing was changed. Try again shortly.";

    /// <summary>When set, every call is answered with this status and no body instead of reaching the store (for example a 400 or a 500 from the store).</summary>
    internal System.Net.HttpStatusCode? AnswerEveryCallWith { get; set; }

    /// <summary>When true, AnswerEveryCallWith applies only to writes (not GET).</summary>
    internal bool AnswerOnlyWrites { get; set; }

    /// <summary>When set, every write (not GET) is answered with what this makes instead of reaching the store (for example the store's own 429 or 413).</summary>
    internal Func<HttpResponseMessage>? WriteAnswer { get; set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Attempts++;
        if (AnswerEveryCallWith is not null && (!AnswerOnlyWrites || request.Method != HttpMethod.Get))
        {
            return new HttpResponseMessage(AnswerEveryCallWith.Value) { RequestMessage = request };
        }

        if (WriteAnswer is not null && request.Method != HttpMethod.Get)
        {
            var answer = WriteAnswer();
            answer.RequestMessage = request;
            return answer;
        }

        if (WritesToAnswerWithStoreBusy > 0 && request.Method != HttpMethod.Get)
        {
            WritesToAnswerWithStoreBusy--;
            return new HttpResponseMessage(System.Net.HttpStatusCode.ServiceUnavailable)
            {
                RequestMessage = request,
                Content = new StringContent("{\"code\":\"STORE_UNAVAILABLE\",\"message\":\"" + StoreBusyMessage + "\",\"requestId\":\"x\"}", System.Text.Encoding.UTF8, "application/json"),
            };
        }

        if (ReadsToAnswerWith503 > 0 && request.Method == HttpMethod.Get)
        {
            ReadsToAnswerWith503--;
            return new HttpResponseMessage(System.Net.HttpStatusCode.ServiceUnavailable) { RequestMessage = request };
        }

        if (BeforeNextWrite is not null && request.Method != HttpMethod.Get)
        {
            var rivalWrite = BeforeNextWrite;
            BeforeNextWrite = null;
            await rivalWrite();
        }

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
        return await base.SendAsync(request, cancellationToken);
    }
}
