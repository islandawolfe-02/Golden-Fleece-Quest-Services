using System.Net;
using System.Text;

namespace Academy.Hint.Tests;

/// <summary>
/// A stand-in for the model behind the gateway (no socket is opened). Each call takes the next scripted answer; when the
/// script runs out, the last answer repeats. An answer is a status and a body, or an exception to throw.
/// </summary>
internal sealed class ScriptedModelHandler : HttpMessageHandler
{
    private readonly List<Func<HttpResponseMessage>> script = [];
    private int next;

    /// <summary>How many requests reached the model.</summary>
    internal int Calls { get; private set; }

    /// <summary>The last request's path, X-Request-Id header and body text.</summary>
    internal string? LastPath { get; private set; }

    internal string? LastRequestId { get; private set; }

    internal string? LastBody { get; private set; }

    internal ScriptedModelHandler Then(HttpStatusCode status, string body = "")
    {
        script.Add(() => new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        return this;
    }

    /// <summary>A 200 answer whose body is the given content (for example one that never ends).</summary>
    internal ScriptedModelHandler ThenContent(HttpContent content)
    {
        script.Add(() => new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        return this;
    }

    internal ScriptedModelHandler ThenThrow(Exception error)
    {
        script.Add(() => throw error);
        return this;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Calls++;
        LastPath = request.RequestUri!.AbsolutePath;
        LastRequestId = request.Headers.TryGetValues("X-Request-Id", out var values) ? values.Single() : null;
        LastBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);

        var position = Math.Min(next, script.Count - 1);
        next++;
        return script[position]();
    }
}
