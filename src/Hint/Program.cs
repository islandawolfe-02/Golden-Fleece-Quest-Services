using Academy.Hint;
using Academy.Shared;

// The hint service: validated advice on the next move, with a deterministic fallback. It reads no storage.
//   RELEASE_LABEL=...   LAB_ENV=...

var builder = WebApplication.CreateBuilder(args);

// Structured logs: one JSON object per line on stdout (named template fields stay queryable).
builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole(options =>
{
    options.UseUtcTimestamp = true;
    options.TimestampFormat = "yyyy-MM-ddTHH:mm:ss.fffZ";
});

// shortcut: step 11 has no network yet, so the model is always "unavailable"; step 12 registers the HTTP client instead.
builder.Services.AddSingleton<IHintModelClient, UnavailableHintModel>();
builder.Services.AddSingleton<HintAdvisor>();

var app = builder.Build();
var environment = app.Configuration["LAB_ENV"] ?? "local";
var release = ReleaseLabel.FromSetting(app.Configuration["RELEASE_LABEL"]);
app.UseLabHeaders(release, environment);
app.UseErrorMapping();

app.MapHealth();
HintRoutes.Map(app);

app.Logger.LogInformation("Release {Release}", release);
await app.RunAsync();

public partial class Program;
