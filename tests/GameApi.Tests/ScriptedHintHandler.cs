using System.Net;
using System.Text;

namespace Academy.Api.Tests;

/// <summary>
/// A stand-in for the hint service (no socket is opened). Every call gets the same answer: a status and body, or an
/// exception to throw. It remembers how many calls arrived and what the last one carried.
/// </summary>
internal sealed class ScriptedHintHandler(HttpStatusCode status, string body, Exception? error = null, Task? waitFor = null, string contentType = "application/json") : HttpMessageHandler
{
    private readonly TaskCompletionSource arrived = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Completes when a request has reached the hint service (before it waits for <c>waitFor</c>).</summary>
    internal Task Arrived => arrived.Task;

    /// <summary>How many requests reached the hint service.</summary>
    internal int Calls { get; private set; }

    internal string? LastPath { get; private set; }

    internal string? LastRequestId { get; private set; }

    internal string? LastBody { get; private set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Calls++;
        LastPath = request.RequestUri!.AbsolutePath;
        LastRequestId = request.Headers.TryGetValues("X-Request-Id", out var values) ? values.Single() : null;
        LastBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        arrived.TrySetResult();
        if (waitFor is not null)
        {
            await waitFor;
        }

        if (error is not null)
        {
            throw error;
        }

        return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, contentType) };
    }
}
