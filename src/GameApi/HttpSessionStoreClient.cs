using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Academy.Shared;

namespace Academy.Api;

// >>> P5 owned: O5, the supplied in-process stores are replaced by this client; the sessions now live in the session-store service
/// <summary>
/// The game-api side of the storage contract: every call goes to the session-store over HTTP (plan 3.3, rows 1 to 3).
/// It sends the caller's request id on every call, so one request can be followed through both services' logs.
/// </summary>
public sealed class HttpSessionStoreClient(HttpClient http) : ISessionStore
{
    private const string requestIdHeader = "X-Request-Id";
    private const string sessionsPath = "/internal/sessions";

    /// <summary>Returns the stored session, or null when the id is unknown (or cannot be an id at all).</summary>
    public async Task<Session?> LoadAsync(string id, string requestId)
    {
        // Trust boundary: an id from the URL is checked before it is put into a path for another service.
        if (!LabHeaders.IsSafeId(id))
        {
            return null;
        }

        using var request = BuildRequest(HttpMethod.Get, $"{sessionsPath}/{id}", requestId);
        using var response = await http.SendAsync(request);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        await ThrowIfFailedAsync(response);
        var stored = await response.Content.ReadFromJsonAsync<StoredSession>(JsonOptions.Web);
        if (stored is null)
        {
            throw new InvalidOperationException("The session-store answered 200 with an empty body.");
        }

        return new Session(stored.SessionId, stored.BoardId, stored.State);
    }

    /// <summary>Stores a new session.</summary>
    public async Task CreateAsync(Session session, string requestId)
    {
        var body = new CreateSessionRequest(session.SessionId, session.BoardId, session.State, FailAfterWrite: false);
        using var request = BuildRequest(HttpMethod.Post, sessionsPath, requestId);
        request.Content = JsonContent.Create(body, options: JsonOptions.Web);
        using var response = await http.SendAsync(request);
        await ThrowIfFailedAsync(response);
    }

    /// <summary>Stores the new state of an existing session after an accepted move.</summary>
    public async Task SaveAsync(Session session, string requestId, bool failAfterWrite = false)
    {
        var body = new SaveMoveRequest(session.State, failAfterWrite);
        using var request = BuildRequest(HttpMethod.Post, $"{sessionsPath}/{session.SessionId}/moves", requestId);
        request.Content = JsonContent.Create(body, options: JsonOptions.Web);
        using var response = await http.SendAsync(request);
        await ThrowIfFailedAsync(response);
    }

    private static HttpRequestMessage BuildRequest(HttpMethod method, string path, string requestId)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Add(requestIdHeader, requestId);
        return request;
    }

    // A 2xx is success. The store's SAVE_FAILED becomes the SaveFailure the error middleware already maps to
    // 500 SAVE_FAILED; anything else is a defect or an outage and ends as 500 INTERNAL_ERROR.
    // shortcut: an unreachable or slow store is also 500 INTERNAL_ERROR for now; step 11 turns it into 503 STORE_UNAVAILABLE.
    private static async Task ThrowIfFailedAsync(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var error = await ReadErrorAsync(response);
        if (error is not null && error.Code == ErrorCodes.SaveFailed)
        {
            throw new SaveFailure(error.Message);
        }

        var code = error is null ? "no error body" : error.Code;
        throw new InvalidOperationException($"The session-store answered {(int)response.StatusCode} ({code}).");
    }

    private static async Task<ErrorBody?> ReadErrorAsync(HttpResponseMessage response)
    {
        try
        {
            return await response.Content.ReadFromJsonAsync<ErrorBody>(JsonOptions.Web);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
// <<< P5 owned
