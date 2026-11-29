using System.Net;
using System.Net.Http.Json;
using Academy.Shared;
using Polly.CircuitBreaker;
using Polly.Timeout;

namespace Academy.Api;

// >>> P5 owned: O5, the supplied in-process stores are replaced by this client; the sessions now live in the session-store service
/// <summary>
/// The game-api side of the storage contract: every call goes to the session-store over HTTP (plan 3.3, rows 1 to 3).
/// It sends the caller's request id on every call, so one request can be followed through both services' logs.
/// </summary>
public sealed class HttpSessionStoreClient(HttpClient http, StoreResilienceSettings resilience, TimeProvider clock, ILogger<HttpSessionStoreClient> log) : ISessionStore
{
    private const string requestIdHeader = "X-Request-Id";
    private const string sessionsPath = "/internal/sessions";
    private const string idempotencyPath = "/internal/idempotency";
    private const string badResponsePrefix = "Bad store response:";
    // Part of the message .NET gives when a body that was already read is read again (the breaker read it once, capped).
    private const string streamAlreadyConsumedText = "already consumed";
    private const int minimumRetryAfterSeconds = 1;
    // Why: a store or a proxy that asks for minutes (or a day) must not make a player wait that long; after this the player may try again anyway.
    private const int maximumRetryAfterSeconds = 60;

    /// <summary>Returns the stored session, or null when the id is unknown (or cannot be an id at all).</summary>
    public async Task<Session?> LoadAsync(string id, string requestId)
    {
        // Trust boundary: an id from the URL is checked before it is put into a path for another service.
        if (!LabHeaders.IsSafeId(id))
        {
            return null;
        }

        using var request = BuildRequest(HttpMethod.Get, $"{sessionsPath}/{id}", requestId);
        using var response = await SendToStoreAsync(request, requestId);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        await ThrowIfFailedAsync(response, requestId);
        var stored = await response.Content.ReadFromJsonAsync<StoredSession>(JsonOptions.Web);
        if (stored is null)
        {
            throw new InvalidOperationException($"{badResponsePrefix} the body is empty.");
        }

        // JSON reading does not enforce non-null fields, so a store that sends {} would otherwise give a half-empty session.
        if (stored.SessionId is null || stored.BoardId is null || stored.State is null || stored.Board is null)
        {
            throw new InvalidOperationException($"{badResponsePrefix} a required field is missing.");
        }

        return new Session(stored.SessionId, stored.BoardId, stored.State, stored.Board, stored.Version);
    }

    /// <summary>Stores a new session.</summary>
    public async Task CreateAsync(Session session, string requestId, int? seed = null)
    {
        var body = new CreateSessionRequest(session.SessionId, session.BoardId, session.State, session.Board, FailAfterWrite: false, seed);
        using var request = BuildRequest(HttpMethod.Post, sessionsPath, requestId);
        request.Content = JsonContent.Create(body, options: JsonOptions.Web);
        using var response = await SendToStoreAsync(request, requestId);
        await ThrowIfFailedAsync(response, requestId);
    }

    /// <summary>Stores the new state after an accepted move and returns the new version, or the stored answer of a replay. A stale expectedVersion throws StaleVersionFailure.</summary>
    public async Task<SavedMove> SaveAsync(Session session, string requestId, bool failAfterWrite = false, long? expectedVersion = null, IdempotencyRecord? idempotency = null)
    {
        // Trust boundary: the id is put into a path for another service, so it is checked here as in LoadAsync (step 20b).
        if (!LabHeaders.IsSafeId(session.SessionId))
        {
            throw new ArgumentException("The session id cannot be an id.", nameof(session));
        }

        var body = new SaveMoveRequest(session.State, failAfterWrite, expectedVersion, idempotency);
        using var request = BuildRequest(HttpMethod.Post, $"{sessionsPath}/{session.SessionId}/moves", requestId);
        request.Content = JsonContent.Create(body, options: JsonOptions.Web);
        using var response = await SendToStoreAsync(request, requestId);
        await ThrowIfFailedAsync(response, requestId);

        // The store marks a replay with a header, and then sends the stored answer instead of the session.
        if (response.Headers.Contains(IdempotencyRules.ReplayedHeader))
        {
            var replay = await response.Content.ReadFromJsonAsync<StoredIdempotency>(JsonOptions.Web);
            if (replay is null || replay.ResponseBody is null)
            {
                throw new InvalidOperationException($"{badResponsePrefix} the replay is empty.");
            }

            return new SavedMove(replay.ResultVersion, replay);
        }

        var saved = await response.Content.ReadFromJsonAsync<StoredSession>(JsonOptions.Web);
        if (saved is null)
        {
            throw new InvalidOperationException($"{badResponsePrefix} the body is empty.");
        }

        return new SavedMove(saved.Version);
    }

    /// <summary>The remembered key, or null when it is unknown, expired, or cannot be a key at all.</summary>
    public async Task<StoredIdempotency?> FindKeyAsync(string key, string requestId)
    {
        // Trust boundary: a key from a header is checked before it is put into a path for another service.
        if (!IdempotencyRules.IsValidKey(key))
        {
            return null;
        }

        using var request = BuildRequest(HttpMethod.Get, $"{idempotencyPath}/{key}", requestId);
        using var response = await SendToStoreAsync(request, requestId);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        await ThrowIfFailedAsync(response, requestId);
        var known = await response.Content.ReadFromJsonAsync<StoredIdempotency>(JsonOptions.Web);
        if (known is null || known.SessionId is null || known.BodyHash is null || known.ResponseBody is null)
        {
            throw new InvalidOperationException($"{badResponsePrefix} the key record is incomplete.");
        }

        return known;
    }

    // The one place that sends to the store. A failed or slow call becomes a StoreUnavailableFailure (503 STORE_UNAVAILABLE); for a write the result is
    // "unknown" unless the connection itself failed. The pipeline of step 11 (StoreResilience) retries reads and
    // opens a circuit breaker; an open breaker means the store was not called, so nothing was changed.
    private async Task<HttpResponseMessage> SendToStoreAsync(HttpRequestMessage request, string requestId)
    {
        try
        {
            return await http.SendAsync(request);
        }
        catch (HttpRequestException ex)
        {
            // The exception type and kind say WHY the store counts as down (refused, reset, DNS), which the 503 does not.
            log.LogWarning("Session-store unreachable for {RequestId}: {ExceptionType} {RequestError}: {Reason}", requestId, ex.GetType().Name, ex.HttpRequestError, ex.Message);
            throw new StoreUnavailableFailure($"The session-store could not be reached: {ex.Message}", resultUnknown: IsWrite(request) && !FailedBeforeSending(ex));
        }
        // HttpClient reports its own timeout as a TaskCanceledException wrapping a TimeoutException; any other
        // cancellation (the caller going away) is not an outage and is left alone.
        catch (TaskCanceledException ex) when (ex.InnerException is TimeoutException)
        {
            throw new StoreUnavailableFailure("The session-store did not answer in time.", resultUnknown: IsWrite(request));
        }
        // An answer body that was already read once (by the breaker's capped reader) cannot be read again: the answer is lost, and for
        // a write nobody knows what the store did. Only this case is an outage; any other InvalidOperationException is a bug in our
        // own code and surfaces as a 500 (step 20a).
        // shortcut: the case is told apart by the .NET message text "already consumed"; upgrade path: a typed exception from the breaker's reader.
        catch (InvalidOperationException ex) when (ex.Message.Contains(streamAlreadyConsumedText, StringComparison.Ordinal))
        {
            log.LogWarning("Session-store answer could not be read for {RequestId}: {ExceptionType}: {Reason}", requestId, ex.GetType().Name, ex.Message);
            throw new StoreUnavailableFailure("The session-store answer could not be read.", resultUnknown: IsWrite(request));
        }
        // The pipeline's own timeout (an attempt or all the tries took too long).
        catch (TimeoutRejectedException)
        {
            throw new StoreUnavailableFailure("The session-store did not answer in time.", resultUnknown: IsWrite(request));
        }
        // The breaker is open: the request was never sent, so nothing was changed, and the answer says when to come back.
        catch (BrokenCircuitException)
        {
            throw new StoreUnavailableFailure("The session-store circuit breaker is open.", resultUnknown: false, RetryAfterSeconds());
        }
    }

    // The whole break time, rounded up and at least one. This is an UPPER BOUND, not a countdown: the breaker tries the
    // store again after at most this long (the exception does not say how much of the break is left, so a request that
    // arrives late in the break is told a longer wait than needed). A Retry-After of 0 would mean "retry now".
    private int RetryAfterSeconds()
    {
        var seconds = (int)Math.Ceiling(resilience.BreakerBreakDuration.TotalSeconds);
        return Math.Max(seconds, minimumRetryAfterSeconds);
    }

    // The wait the store asked for in its Retry-After header (seconds, or an HTTP date counted from the injected clock), rounded up
    // and kept between one second (a Retry-After of 0 would mean "retry now") and the maximum; one second when the store sent none.
    private int RetryAfterSecondsFrom(HttpResponseMessage response)
    {
        var header = response.Headers.RetryAfter;
        TimeSpan? asked = header?.Delta;
        if (asked is null && header?.Date is not null)
        {
            asked = header.Date.Value - clock.GetUtcNow();
        }

        if (asked is null)
        {
            return minimumRetryAfterSeconds;
        }

        // Clamped as a double first, so a huge value can never overflow the int.
        var clamped = Math.Clamp(Math.Ceiling(asked.Value.TotalSeconds), minimumRetryAfterSeconds, maximumRetryAfterSeconds);
        return (int)clamped;
    }

    // A read cannot change anything, so only a write can leave an unknown result.
    private static bool IsWrite(HttpRequestMessage request)
    {
        return request.Method != HttpMethod.Get;
    }

    // Only a failure to connect (or to find the host) proves the request never reached the store. Any other failure,
    // for example a connection reset while the answer was awaited, may come after the store committed the write.
    private static bool FailedBeforeSending(HttpRequestException ex)
    {
        return ex.HttpRequestError == HttpRequestError.ConnectionError
            || ex.HttpRequestError == HttpRequestError.NameResolutionError;
    }

    private static HttpRequestMessage BuildRequest(HttpMethod method, string path, string requestId)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Add(requestIdHeader, requestId);
        return request;
    }

    // A 2xx is success. A 404 is a session that is gone (game-api's own 404 NOT_FOUND). The store's SAVE_FAILED
    // becomes the SaveFailure the error middleware already maps to 500 SAVE_FAILED; anything else is a defect or an
    // defect and ends as 500 INTERNAL_ERROR. An unreachable or slow store never gets here (see SendToStoreAsync).
    private async Task ThrowIfFailedAsync(HttpResponseMessage response, string requestId)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            throw new NotFoundFailure("The session-store does not know this session.");
        }

        // The store's own limits (step 14a). A 429 is "busy, nothing was changed": the request was refused before it ran, so the
        // caller waits as long as the store asked. A 413 is a body over the store's limit: the player's own body was already
        // inside game-api's limit, so the oversized body is game-api's own call (step 16a). It is OUR mismatch, not the player's
        // fault, so it is a 500 INTERNAL_ERROR through the unhandled path, logged here with the request id; nothing was changed.
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            throw new StoreUnavailableFailure("The session-store is over its own rate limit (429).", resultUnknown: false, RetryAfterSecondsFrom(response));
        }

        if (response.StatusCode == HttpStatusCode.RequestEntityTooLarge)
        {
            log.LogError("Server-side limit mismatch for {RequestId}: the session-store refused game-api's own request body as too large (413); nothing was changed", requestId);
            throw new InvalidOperationException("The session-store refused the request body as too large (413): a limit mismatch between game-api and the store.");
        }

        var error = await StoreErrors.ReadAsync(response);

        // 502, 503 and 504 (still there after the reads were tried again) mean the store is down: the same 503 as a refused connection.
        if (StoreResilience.IsUnavailableStatus(response.StatusCode))
        {
            // The store's own STORE_UNAVAILABLE answer (its database was busy) says nothing was written. Any other 5xx, for
            // example from a proxy, proves nothing: only a proven read leaves nothing unknown, and a request we cannot see is
            // treated as a write, which is the honest side.
            var storeSaysNothingChanged = StoreBusyAnswer.Matches(error);
            var isRead = response.RequestMessage is not null && response.RequestMessage.Method == HttpMethod.Get;
            throw new StoreUnavailableFailure($"The session-store answered {(int)response.StatusCode}.", resultUnknown: !isRead && !storeSaysNothingChanged);
        }

        if (response.StatusCode == HttpStatusCode.PreconditionFailed && error is not null && error.Code == ErrorCodes.StaleVersion)
        {
            throw new StaleVersionFailure();
        }

        if (response.StatusCode == HttpStatusCode.UnprocessableEntity && error is not null && error.Code == ErrorCodes.IdempotencyKeyReused)
        {
            throw new IdempotencyKeyReusedFailure();
        }

        if (error is not null && error.Code == ErrorCodes.SaveFailed)
        {
            throw new SaveFailure(error.Message);
        }

        var code = error is null ? "no error body" : error.Code;
        throw new InvalidOperationException($"The session-store answered {(int)response.StatusCode} ({code}).");
    }
}
// <<< P5 owned
