using Academy.Hint;
using Academy.Shared;
using Microsoft.Extensions.DependencyInjection.Extensions;

// The hint service: validated advice on the next move, with a deterministic fallback. It reads no storage.
//   MODEL_URL=...   RELEASE_LABEL=...   LAB_ENV=...

var builder = WebApplication.CreateBuilder(args);

// Structured logs: one JSON object per line on stdout (named template fields stay queryable).
builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole(options =>
{
    options.UseUtcTimestamp = true;
    options.TimestampFormat = "yyyy-MM-ddTHH:mm:ss.fffZ";
});

// The model is reached over HTTP (through the egress gateway in the cluster) with a timeout, a retry and a circuit breaker.
builder.Services.TryAddSingleton(TimeProvider.System);
builder.Services.TryAddSingleton(ModelResilienceSettings.Default);
builder.Services.AddHttpClient<IHintModelClient, HttpHintModelClient>((provider, client) =>
        client.BaseAddress = ModelSettings.ReadUrl(provider.GetRequiredService<IConfiguration>()))
    .AddModelResilience();
builder.Services.AddSingleton<HintAdvisor>();
builder.Services.AddOpenApi(); // step 15: the OpenAPI document of this service (ADR 0006)

// Why 200 per 10 s: only game-api calls this service, one call per player hint, so this is far above real use and only stops a
// loop with a bug. It is not a user limit (the public limits are in game-api). A proposal until the load test.
builder.Services.AddServiceBackstopLimiter(new RateLimitRule(200, TimeSpan.FromSeconds(10)));

var app = builder.Build();

// Fail fast: without the model address every hint would fall back, so stop at start-up and name the setting.
ModelSettings.ReadUrl(app.Configuration);
var environment = app.Configuration["LAB_ENV"] ?? "local";
var release = ReleaseLabel.FromSetting(app.Configuration["RELEASE_LABEL"]);
app.UseLabHeaders(release, environment);
app.UseRateLimiter();
app.UseRequestSizeLimit(RequestLimits.HintMaximumBodyBytes);
app.UseErrorMapping();

app.MapHealth();
HintRoutes.Map(app);
app.MapOpenApi(); // step 15: GET /openapi/v1.json

app.Logger.LogInformation("Release {Release}", release);
await app.RunAsync();

public partial class Program;
