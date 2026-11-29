using System.Text.Json;
using Academy.Shared;

namespace Academy.Api;

// >>> P5 owned: step 14a, the reading of the store's error body moved out of the client so the circuit breaker can read it too; step 16a, the read is capped
/// <summary>Reads the error body of an answer from the session-store.</summary>
internal static class StoreErrors
{
    // Why: a real answer body is a few hundred bytes (the largest, a session with its board, is a few KB). A broken store or a proxy must not make game-api buffer megabytes
    // for every call, so anything longer is treated as "no readable body". The HttpClient of the store uses the same limit (Registrations).
    internal const long MaximumBodyBytes = 64 * 1024;

    /// <summary>
    /// The error body, or null when there is none that can be read: a proxy may answer with an HTML page, an odd character
    /// set or a body over the cap, and the connection may drop or be cancelled while the body is read (all of these mean
    /// "no readable body", and the caller decides from the status code). The body is buffered up to the cap, so the circuit
    /// breaker and the client can both read it.
    /// </summary>
    internal static async Task<ErrorBody?> ReadAsync(HttpResponseMessage response, CancellationToken cancellationToken = default)
    {
        try
        {
            await response.Content.LoadIntoBufferAsync(MaximumBodyBytes, cancellationToken);
            var text = await response.Content.ReadAsStringAsync(cancellationToken);
            return JsonSerializer.Deserialize<ErrorBody>(text, JsonOptions.Web);
        }
        catch (JsonException)
        {
            return null;
        }
        catch (NotSupportedException)
        {
            return null;
        }
        catch (HttpRequestException)
        {
            return null;
        }
        catch (IOException)
        {
            return null;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        // A body that failed half way cannot be read a second time (the stream is used up).
        catch (InvalidOperationException)
        {
            return null;
        }
    }
}
// <<< P5 owned
