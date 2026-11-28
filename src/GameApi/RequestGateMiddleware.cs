namespace Academy.Api;

// >>> P5 owned: O5, the supplied UseRequestGate (was in Plumbing.cs) moved here, behaviour unchanged (O8 narrows it in step 14)
public static class RequestGateMiddleware
{
    private const string apiPrefix = "/api";

    /// <summary>Only one /api request at a time in this training host.</summary>
    public static IApplicationBuilder UseRequestGate(this IApplicationBuilder app)
    {
        return app.Use(async (context, next) =>
        {
            if (!context.Request.Path.StartsWithSegments(apiPrefix))
            {
                await next(context);
                return;
            }

            await context.RequestServices.GetRequiredService<RequestGate>().RunAsync(() => next(context));
        });
    }
}
// <<< P5 owned
