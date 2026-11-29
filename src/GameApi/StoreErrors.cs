using System.Text.Json;
using Academy.Shared;

namespace Academy.Api;

// >>> P5 owned: step 14a, the reading of the store's error body moved out of the client so the circuit breaker can read it too
/// <summary>Reads the error body of an answer from the session-store.</summary>
internal static class StoreErrors
{
    /// <summary>
    /// The error body, or null when there is none that can be read: a proxy may answer with an HTML page or an odd character
    /// set, and the connection may drop while the body is read. It is read as text, which can be repeated, so the circuit breaker
    /// and the client can both read it.
    /// </summary>
    internal static async Task<ErrorBody?> ReadAsync(HttpResponseMessage response)
    {
        try
        {
            // The text, not the stream: the content is buffered, so it can be read as text again by the next reader.
            var text = await response.Content.ReadAsStringAsync();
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
    }
}
// <<< P5 owned
