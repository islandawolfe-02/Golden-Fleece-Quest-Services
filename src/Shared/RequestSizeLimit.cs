using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

namespace Academy.Shared;

/// <summary>
/// The request body size limit of a service. A body over the limit is answered 413 PAYLOAD_TOO_LARGE in the one error shape,
/// before anything reads or writes, so a rejection changes nothing.
/// </summary>
public static class RequestSizeLimit
{
    private const string tooLargeMessage = "The request body is too large; nothing was changed.";

    /// <summary>Refuses a body longer than maximumBytes. Put it after UseLabHeaders, so the answer carries the request id.</summary>
    public static IApplicationBuilder UseRequestSizeLimit(this IApplicationBuilder app, int maximumBytes)
    {
        return app.Use(async (context, next) =>
        {
            // A body that says up front it is too big is refused before anything reads it.
            if (context.Request.ContentLength > maximumBytes)
            {
                await Refuse(context);
                return;
            }

            // A body sent in chunks (no length up front) is counted by the real server while it is read, and the error
            // middleware turns its 413 into our shape. The in-memory test host does not count, so this path is shown only
            // by a real process (evidence/step-14-GREEN-smoke-real-process.txt), not by a unit test.
            var feature = context.Features.Get<IHttpMaxRequestBodySizeFeature>();
            if (feature is not null && !feature.IsReadOnly)
            {
                feature.MaxRequestBodySize = maximumBytes;
            }

            await next(context);
        });
    }

    /// <summary>Writes the 413 answer: code, message and the request id.</summary>
    public static async Task Refuse(HttpContext context)
    {
        await ErrorResponse.Create(context, StatusCodes.Status413PayloadTooLarge, ErrorCodes.PayloadTooLarge, tooLargeMessage).ExecuteAsync(context);
    }
}
