using System.Net;

namespace Academy.Hint.Tests;

/// <summary>
/// A reply body that never announces its length and keeps writing 1 KB chunks (up to 20 MB). It counts what was written, so a
/// test can see how much of a runaway reply the reader pulled in before it gave up.
/// </summary>
internal sealed class EndlessContent : HttpContent
{
    private const int chunkBytes = 1024;
    private const int chunkCount = 20 * 1024;

    internal long BytesWritten { get; private set; }

    protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
    {
        var chunk = new byte[chunkBytes];
        Array.Fill(chunk, (byte)'x');
        for (var number = 0; number < chunkCount; number++)
        {
            await stream.WriteAsync(chunk);
            BytesWritten += chunkBytes;
        }
    }

    protected override bool TryComputeLength(out long length)
    {
        length = 0;
        return false;
    }
}
