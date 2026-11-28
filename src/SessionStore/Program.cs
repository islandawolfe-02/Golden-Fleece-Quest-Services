using Academy.SessionStore;
using Academy.Shared;

// The session-store service: the supplied persistence (SQLite through EF Core) behind an internal HTTP API.
//   GAME_DB=/data/game.db   TRAINING_FAILURES=1   RELEASE_LABEL=...   LAB_ENV=...
//   dotnet SessionStore.dll --migrate     explicit migration, then exit (the container init step)

const string DefaultReleaseLabel = "unknown";

var migrate = args.Contains("--migrate");
var builder = WebApplication.CreateBuilder(args.Where(a => a != "--migrate").ToArray());

// Structured logs: one JSON object per line on stdout (named template fields stay queryable).
builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole(options =>
{
    options.UseUtcTimestamp = true;
    options.TimestampFormat = "yyyy-MM-ddTHH:mm:ss.fffZ";
});

builder.Services.AddSessionStore(builder.Configuration);

var app = builder.Build();
if (migrate)
{
    return await MigrateCommand.RunAsync(app.Services, Console.Out, Console.Error);
}

var environment = app.Configuration["LAB_ENV"] ?? "local";
// An empty or blank value (a Kubernetes value of "") means "no label", so it also gets the default.
var configuredLabel = app.Configuration["RELEASE_LABEL"];
var release = string.IsNullOrWhiteSpace(configuredLabel) ? DefaultReleaseLabel : configuredLabel;
app.UseLabHeaders(release, environment);
app.UseErrorMapping();

app.MapHealth();
SessionRoutes.Map(app);

app.Logger.LogInformation("Release {Release}; training failures {Failures}", release,
    app.Configuration["TRAINING_FAILURES"] == "1" ? "on" : "off");
await app.RunAsync();
return 0;

public partial class Program;
