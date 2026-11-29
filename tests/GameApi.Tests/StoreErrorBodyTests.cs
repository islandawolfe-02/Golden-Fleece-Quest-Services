using System.Net;
using Xunit;
using static Academy.Api.Tests.GameCalls;

namespace Academy.Api.Tests;

/// <summary>
/// Step 16a: the error body of a store answer is read with a size cap, and a body that breaks while it is read is an outage
/// (503 STORE_UNAVAILABLE), never a raw exception (500). The bodies are made here; nothing is slow and nothing sleeps.
/// </summary>
public class StoreErrorBodyTests
{
    private const string requestIdHeader = "X-Request-Id";

    // 5 MB: far more than any error body (the cap is a few KB), but small enough that an uncapped read still ends.
    private const long hugeBodyBytes = 5 * 1024 * 1024;

    // The most a test accepts to see read from a huge body: the cap plus one copy buffer, with room to spare.
    private const long mostBytesAllowedToBeRead = 256 * 1024;

    /// <summary>A body that makes its bytes on demand, counts every byte handed out, and can break after some bytes.</summary>
    private sealed class MadeUpContent(long length, long breakAfter = -1) : HttpContent
    {
        private long handedOut;
        private bool used;

        internal long BytesRead => Interlocked.Read(ref handedOut);

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            // Like a body read from a socket: it can be read once, and a second read is an error.
            if (used)
            {
                throw new InvalidOperationException("The stream was already consumed.");
            }

            used = true;
            var chunk = new byte[8192];
            Array.Fill(chunk, (byte)'x');
            long written = 0;
            while (written < length)
            {
                if (breakAfter >= 0 && written >= breakAfter)
                {
                    throw new IOException("The connection broke while the body was read.");
                }

                var size = (int)Math.Min(chunk.Length, length - written);
                await stream.WriteAsync(chunk.AsMemory(0, size));
                written += size;
                Interlocked.Add(ref handedOut, size);
            }
        }

        protected override bool TryComputeLength(out long computed)
        {
            computed = -1;
            return false;
        }
    }

    private static async Task<HttpResponseMessage> MoveEastAsync(SplitHost host, string id, string requestId)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/sessions/{id}/actions") { Content = Json("{\"type\":\"move\",\"direction\":\"east\"}") };
        request.Headers.Add(requestIdHeader, requestId);
        return await host.Game.SendAsync(request);
    }

    [Fact]
    public async Task A_huge_503_body_from_the_store_is_read_only_up_to_the_cap_and_the_answer_is_503_STORE_UNAVAILABLE()
    {
        // Arrange
        await using var host = await SplitHost.StartAsync();
        var id = await CreateSessionAsync(host, ReferenceBoardId);
        var content = new MadeUpContent(hugeBodyBytes);
        host.Recorder.WriteAnswer = () => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) { Content = content };

        // Act
        using var response = await MoveEastAsync(host, id, "req-16a-huge-body");
        host.Recorder.WriteAnswer = null;

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("STORE_UNAVAILABLE", (await ReadJsonAsync(response))["code"]!.GetValue<string>());
        Assert.True(content.BytesRead <= mostBytesAllowedToBeRead, $"{content.BytesRead} bytes were read from the body");
    }

    [Fact]
    public async Task A_503_body_that_breaks_while_it_is_read_is_an_outage_503_not_a_500()
    {
        // Arrange: the connection drops after 1 KB of the body.
        await using var host = await SplitHost.StartAsync();
        var id = await CreateSessionAsync(host, ReferenceBoardId);
        host.Recorder.WriteAnswer = () => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) { Content = new MadeUpContent(hugeBodyBytes, breakAfter: 1024) };

        // Act
        using var response = await MoveEastAsync(host, id, "req-16a-broken-body");
        host.Recorder.WriteAnswer = null;

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("STORE_UNAVAILABLE", (await ReadJsonAsync(response))["code"]!.GetValue<string>());
    }

    // Step 20a: only an answer over the size limit is "could not be read" (503); any other InvalidOperationException is a bug in our own code.
    [Fact]
    public async Task A_200_answer_over_the_size_limit_is_an_outage_503_STORE_UNAVAILABLE()
    {
        // Arrange
        await using var host = await SplitHost.StartAsync();
        var id = await CreateSessionAsync(host, ReferenceBoardId);
        host.Recorder.WriteAnswer = () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new MadeUpContent(hugeBodyBytes) };

        // Act
        using var response = await MoveEastAsync(host, id, "req-20a-huge-ok-body");
        host.Recorder.WriteAnswer = null;

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("STORE_UNAVAILABLE", (await ReadJsonAsync(response))["code"]!.GetValue<string>());
    }

    [Fact]
    public async Task An_unrelated_InvalidOperationException_from_the_store_call_is_a_500_INTERNAL_ERROR_not_an_outage()
    {
        // Arrange: a programming error (not an oversized answer) surfaces while the save is sent.
        await using var host = await SplitHost.StartAsync();
        var id = await CreateSessionAsync(host, ReferenceBoardId);
        host.Recorder.FailWith = new InvalidOperationException("A bug in our own code.");
        host.Recorder.FailOnlyWrites = true;

        // Act
        using var response = await MoveEastAsync(host, id, "req-20a-bug");
        host.Recorder.FailWith = null;

        // Assert
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("INTERNAL_ERROR", (await ReadJsonAsync(response))["code"]!.GetValue<string>());
    }
}
