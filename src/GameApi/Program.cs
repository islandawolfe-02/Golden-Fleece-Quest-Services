using System.Diagnostics;
using Academy.Api;
using Academy.Api.Boards;
using Academy.Api.SecureChannel;
using Academy.Shared;

// Supplied startup for the integrated Week 5 release (API + rules + hint + telemetry).
// >>> P5 owned: O5, game-api has no database or migration step any more; the sessions live in the session-store
//   SESSION_STORE_URL=...   TRAINING_FAILURES=1   HINT_URL=...   COLLECTOR_URL=...
// <<< P5 owned

var builder = WebApplication.CreateBuilder(args); // P5 owned: O5 (was: without the --migrate argument)

// Structured logs: one JSON object per line on stdout (named template fields stay queryable).
// >>> P5 owned: step 16, the supplied console logging is replaced by the shared structured console
builder.Logging.AddStructuredConsole(); // JSON lines with the RequestId and TraceId scopes
// <<< P5 owned

builder.Services.AddGameServices(); // P5 owned: O5 (the configuration is read when first needed)
builder.Services.AddHintAdapter(builder.Configuration);
builder.Services.AddOpenApi(); // P5 owned: step 15, the OpenAPI document of this service (ADR 0006)
Telemetry.Start(builder.Services, builder.Configuration);

var app = builder.Build();

// >>> P5 owned: O5, fail fast: without the store's address every request would fail, so stop at start-up and name the setting
SessionStoreSettings.ReadUrl(app.Configuration);
// ADR 0019: the secure channel needs AES-GCM from the operating system's crypto library, so stop at start-up when it is missing
if (!System.Security.Cryptography.AesGcm.IsSupported)
    throw new InvalidOperationException("AES-GCM is not supported on this platform; the secure channel (ADR 0019) cannot run.");
HintSettings.ReadUrl(app.Configuration); // step 20b: a bad HINT_URL stops start-up too (a missing one means the local default)
// <<< P5 owned

// >>> P5 owned: O7, fail fast: a missing or damaged fallback board file stops start-up (UNAVAILABLE_FILE or INVALID_FILE)
app.Services.GetRequiredService<FallbackBoardHolder>().Board =
    await FallbackBoardLoader.LoadAsync(FallbackBoardSettings.ReadPath(app.Configuration));
// <<< P5 owned

var environment = app.Configuration["LAB_ENV"] ?? "local";
// >>> P5 owned: O3, the release label comes from RELEASE_LABEL instead of a constant in the code
// The image reports the label it was started with. The shared helper trims it and defaults to "unknown",
// the same way in every service.
var release = ReleaseLabel.FromSetting(app.Configuration["RELEASE_LABEL"]);
// <<< P5 owned
app.UseLabHeaders(release, environment);

// >>> P5 owned: step 16 (action telemetry and the middleware order), step 16a (the completion line is always written)
// Action telemetry wraps the limits and the error mapping, so a failed save is already a 500 when it is tagged, and a move refused by a limit is still logged.
// shortcut: a flood of refused requests also writes one log line and one span each (the owner wants every 429 and 413 traceable); upgrade path: sampling.
app.Use(async (context, next) =>
{
    if (!Telemetry.IsAction(context))
    {
        await next(context);
        return;
    }

    using var action = Telemetry.Actions.StartActivity("game.action");
    var timer = Stopwatch.StartNew();
    try
    {
        await next(context);
    }
    catch
    {
        // Nothing below answered (the error mapping did not catch it), so the server will send a 500: the line and the span say so.
        if (!context.Response.HasStarted)
        {
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        }

        throw;
    }
    finally
    {
        // Also when something below threw: the line and the tags still say what was answered (or 500 if nothing was).
        // >>> W5.07 owned: action completion tags and structured log statement
        var status = context.Response.StatusCode;
        var outcome = status is >= 200 and < 300 ? "accepted" : "rejected";
        var traceId = action?.TraceId.ToString();
        action?.SetTag("requestId", context.TraceIdentifier);
        action?.SetTag("status", status);
        action?.SetTag("outcome", outcome);
        action?.SetTag("traceId", traceId);
        action?.SetTag("durationMs", timer.ElapsedMilliseconds);
        if (status >= 500) action?.SetStatus(ActivityStatusCode.Error, "action failed");
        app.Logger.LogInformation("Game action {RequestId} completed {Status} {Outcome} {TraceId}",
            context.TraceIdentifier, status, outcome, traceId);
        // <<< W5.07 owned
    }
});
// <<< P5 owned

// >>> P5 owned: O8, the limits come right after the request id (so a 429 or 413 carries it) and before the gate (so a flood
// cannot queue behind it): the rate limit first, then the body size. Step 16 moved them inside the action telemetry above,
// so a move refused by a limit is still logged as a game action with its request id (criterion 5 follows it).
app.UseRateLimiter();
// ADR 0019: every body on a required route arrives encrypted, so this limit is the 2 KB encrypted size; the 1 KB plain limit
// (RequestLimits.GameApiMaximumBodyBytes) is applied again by the secure channel after decryption.
app.UseRequestSizeLimit(SecureChannelMiddleware.MaximumEncryptedBodyBytes);
app.UseSecureChannel();
// <<< P5 owned

app.UseErrorMapping();
app.UseRequestGate();
// P5 owned: O17, the static files (UseDefaultFiles, UseStaticFiles) are gone: the web app is a separate service

app.MapHealth();
Routes.Map(app);
app.MapOpenApi(); // P5 owned: step 15, GET /openapi/v1.json

// P5 owned: O3 (was the constant) and O5 (the store is now the session-store service, logged by its address)
app.Logger.LogInformation("Release {Release}; session-store {SessionStoreUrl}; training failures {Failures}", release,
    app.Configuration[SessionStoreSettings.UrlSettingName], app.Configuration["TRAINING_FAILURES"] == "1" ? "on" : "off");
await app.RunAsync();
return 0;

// >>> P5 owned: O4, lets the tests start this host (WebApplicationFactory)
public partial class Program;
// <<< P5 owned
