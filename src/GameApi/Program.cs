using System.Diagnostics;
using Academy.Api;

// Supplied startup for the integrated Week 5 release (browser + API + rules + SQLite + hint + telemetry).
//   STORE=sqlite GAME_DB=/data/game.db   TRAINING_FAILURES=1   HINT_URL=...   COLLECTOR_URL=...
//   dotnet Api.dll --migrate     explicit migration, then exit (the container init step)

// >>> P5 owned: O3, the release label comes from RELEASE_LABEL instead of a constant in the code
// The image reports the label it was started with. Default "unknown": a build with no label must not claim "known-good".
const string DefaultReleaseLabel = "unknown";
// <<< P5 owned

var migrate = args.Contains("--migrate");
var builder = WebApplication.CreateBuilder(args.Where(a => a != "--migrate").ToArray());

// Structured logs: one JSON object per line on stdout (named template fields stay queryable).
builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole(options =>
{
    options.UseUtcTimestamp = true;
    options.TimestampFormat = "yyyy-MM-ddTHH:mm:ss.fffZ";
});

builder.Services.AddGameServices(builder.Configuration);
builder.Services.AddHintAdapter(builder.Configuration);
Telemetry.Start(builder.Services, builder.Configuration);

var app = builder.Build();
if (migrate) return await Plumbing.MigrateAsync(app);

var environment = app.Configuration["LAB_ENV"] ?? "local";
// >>> P5 owned: O3, read the label once for the header and the start-up log line
// An empty or blank value (Kubernetes `value: ""`) means "no label", so it also gets the default.
var configuredLabel = app.Configuration["RELEASE_LABEL"];
var release = string.IsNullOrWhiteSpace(configuredLabel) ? DefaultReleaseLabel : configuredLabel;
// <<< P5 owned
app.UseLabHeaders(release, environment);

// Action telemetry wraps the error mapping, so a failed save is already a 500 when it is tagged.
app.Use(async (context, next) =>
{
    if (!Telemetry.IsAction(context))
    {
        await next(context);
        return;
    }

    using var action = Telemetry.Actions.StartActivity("game.action");
    var timer = Stopwatch.StartNew();
    await next(context);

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
});

app.UseErrorMapping();
app.UseRequestGate();
app.UseDefaultFiles();
app.UseStaticFiles();

app.MapHealth();
Routes.Map(app);

app.Logger.LogInformation("Release {Release}; store {Store}; training failures {Failures}", release, // P5 owned: O3 (was the constant)
    app.Configuration["STORE"] ?? "memory", app.Configuration["TRAINING_FAILURES"] == "1" ? "on" : "off");
await app.RunAsync();
return 0;

// >>> P5 owned: O4, lets the tests start this host (WebApplicationFactory)
public partial class Program;
// <<< P5 owned
