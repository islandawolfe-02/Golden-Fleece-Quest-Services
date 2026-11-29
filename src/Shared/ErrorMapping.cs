using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Academy.Shared;

/// <summary>Turns exceptions into the one error body (moved from the supplied Plumbing.cs).</summary>
public static class ErrorMapping
{
    private const string saveFailedMessage = "The session could not be saved; confirmed state is unchanged.";
    private const string storeRefusedMessage = "The session store is not available right now; nothing was changed. Try again shortly.";
    // After a timeout the store may have committed the write, so the caller is told to reload, not that nothing changed.
    // ADR-0007 idempotency keys (steps 9 and 10) make a retry safe.
    private const string storeTimeoutMessage = "The session store did not answer in time; the result is unknown. Reload the session before trying again.";
    private const string staleVersionMessage = "The session changed since you loaded it; reload it and try again. Nothing was changed.";
    private const string keyReusedMessage = "This Idempotency-Key was already used for a different request; nothing was changed.";
    private const string notFoundMessage = "Session not found";
    private const string unexpectedMessage = "Unexpected server error.";

    /// <summary>Maps a controlled save failure to 500 SAVE_FAILED, a missing session to 404 NOT_FOUND, an unreachable or slow session-store to 503 STORE_UNAVAILABLE and anything else to 500 INTERNAL_ERROR (no stack trace in the body).</summary>
    public static IApplicationBuilder UseErrorMapping(this IApplicationBuilder app)
    {
        return app.Use(async (context, next) =>
        {
            try
            {
                await next(context);
            }
            catch (SaveFailure failure) when (!context.Response.HasStarted)
            {
                var log = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Academy.Shared.Errors");
                log.LogWarning("Save failed for {RequestId}: {Reason}", context.TraceIdentifier, failure.Message);
                context.Response.Clear();
                await ErrorResponse.Create(context, 500, ErrorCodes.SaveFailed, saveFailedMessage).ExecuteAsync(context);
            }
            catch (StoreUnavailableFailure failure) when (!context.Response.HasStarted)
            {
                var log = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Academy.Shared.Errors");
                log.LogWarning("Session-store unavailable for {RequestId}: {Reason}", context.TraceIdentifier, failure.Message);
                context.Response.Clear();
                var message = failure.ResultUnknown ? storeTimeoutMessage : storeRefusedMessage;
                if (failure.RetryAfterSeconds is not null)
                {
                    context.Response.Headers.RetryAfter = failure.RetryAfterSeconds.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
                }

                await ErrorResponse.Create(context, 503, ErrorCodes.StoreUnavailable, message).ExecuteAsync(context);
            }
            catch (StaleVersionFailure) when (!context.Response.HasStarted)
            {
                context.Response.Clear();
                await ErrorResponse.Create(context, 412, ErrorCodes.StaleVersion, staleVersionMessage).ExecuteAsync(context);
            }
            catch (IdempotencyKeyReusedFailure) when (!context.Response.HasStarted)
            {
                context.Response.Clear();
                await ErrorResponse.Create(context, 422, ErrorCodes.IdempotencyKeyReused, keyReusedMessage).ExecuteAsync(context);
            }
            // A real server stops reading a body that grows past the limit (UseRequestSizeLimit) with this exception: same 413 answer.
            catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge && !context.Response.HasStarted)
            {
                context.Response.Clear();
                await RequestSizeLimit.Refuse(context);
            }
            catch (NotFoundFailure) when (!context.Response.HasStarted)
            {
                context.Response.Clear();
                await ErrorResponse.Create(context, 404, ErrorCodes.NotFound, notFoundMessage).ExecuteAsync(context);
            }
            // The one allowed catch of Exception (plan R10): the last line of defence, logged and answered safely.
            catch (Exception ex) when (!context.Response.HasStarted)
            {
                var log = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Academy.Shared.Errors");
                log.LogError(ex, "Unhandled error for {RequestId}", context.TraceIdentifier);
                context.Response.Clear();
                await ErrorResponse.Create(context, 500, ErrorCodes.InternalError, unexpectedMessage).ExecuteAsync(context);
            }
        });
    }
}
