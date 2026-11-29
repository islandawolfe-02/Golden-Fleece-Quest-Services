using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Academy.Api.Tests;

/// <summary>One request the stub received: its method, path, headers and body text.</summary>
internal sealed record StubRequest(string Method, string Path, IReadOnlyDictionary<string, string> Headers, string Body);

/// <summary>
/// A small real HTTP server for the tests that need a real socket (for example to see the headers the framework puts on an
/// outgoing call). Network rule of the work laptop: it listens on 127.0.0.1 only, on a port the operating system picks (never
/// 5055 to 5058). Every request is remembered; the answer comes from the function the test gives.
/// </summary>
internal sealed class LoopbackStub : IAsyncDisposable
{
    private readonly WebApplication app;
    private readonly object padlock = new();
    private readonly List<StubRequest> requests = [];
    private readonly List<(Func<StubRequest, bool> Matches, TaskCompletionSource<StubRequest> Done)> waiting = [];

    private LoopbackStub(WebApplication app, string address)
    {
        this.app = app;
        Address = address;
    }

    /// <summary>The base address, for example http://127.0.0.1:41234 (no trailing slash).</summary>
    internal string Address { get; }

    /// <summary>A copy of every request received so far.</summary>
    internal IReadOnlyList<StubRequest> Requests
    {
        get
        {
            lock (padlock)
            {
                return requests.ToList();
            }
        }
    }

    internal static async Task<LoopbackStub> StartAsync(Func<StubRequest, (int Status, string Body)> answer)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var app = builder.Build();
        // Set below, right after the server has started. No request can arrive before that, so the handler may rely on it.
        LoopbackStub? stub = null;
        app.Run(async context =>
        {
            using var reader = new StreamReader(context.Request.Body);
            var headers = context.Request.Headers.ToDictionary(header => header.Key, header => header.Value.ToString(), StringComparer.OrdinalIgnoreCase);
            var request = new StubRequest(context.Request.Method, context.Request.Path.Value ?? "", headers, await reader.ReadToEndAsync());
            stub!.Remember(request);

            var (status, body) = answer(request);
            context.Response.StatusCode = status;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync(body);
        });
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        stub = new LoopbackStub(app, address.TrimEnd('/'));
        return stub;
    }

    /// <summary>Completes with the first request (already received, or arriving later) that matches. The caller adds its own time limit.</summary>
    internal Task<StubRequest> WaitForAsync(Func<StubRequest, bool> matches)
    {
        lock (padlock)
        {
            var known = requests.FirstOrDefault(matches);
            if (known is not null)
            {
                return Task.FromResult(known);
            }

            var done = new TaskCompletionSource<StubRequest>(TaskCreationOptions.RunContinuationsAsynchronously);
            waiting.Add((matches, done));
            return done.Task;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await app.StopAsync();
        await app.DisposeAsync();
    }

    private void Remember(StubRequest request)
    {
        lock (padlock)
        {
            requests.Add(request);
            foreach (var entry in waiting.ToList())
            {
                if (entry.Matches(request))
                {
                    entry.Done.TrySetResult(request);
                    waiting.Remove(entry);
                }
            }
        }
    }
}
