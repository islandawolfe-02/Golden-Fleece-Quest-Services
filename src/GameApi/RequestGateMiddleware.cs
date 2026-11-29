namespace Academy.Api;

// >>> P5 owned: O5, the supplied UseRequestGate (was in Plumbing.cs) moved here; O8 narrows it: only the actions (the writes) take the gate
public static class RequestGateMiddleware
{
    /// <summary>
    /// Only one action (move) at a time in this host. Reads, hints and starts do not wait for the gate, so a slow hint
    /// cannot block a move (the supplied gate covered every /api request).
    /// </summary>
    public static IApplicationBuilder UseRequestGate(this IApplicationBuilder app)
    {
        return app.Use(async (context, next) =>
        {
            if (!Telemetry.IsAction(context))
            {
                await next(context);
                return;
            }

            await context.RequestServices.GetRequiredService<RequestGate>().RunAsync(() => next(context));
        });
    }
}
// <<< P5 owned
