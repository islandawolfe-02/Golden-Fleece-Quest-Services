namespace Academy.Api;

// >>> P5 owned: O10, game-api no longer has a database, so /health only says the process is up (the supplied
// Plumbing.MapHealth checked the Sessions table). Step 16 adds the dependency checks.
public static class HealthEndpoint
{
    // shortcut: process-only until step 16, so no readiness probe may use /health before then (it would say Healthy with the store down).
    private const string healthyText = "Healthy";

    /// <summary>/health and /healthz: 200 "Healthy" while the process runs.</summary>
    public static void MapHealth(this WebApplication app)
    {
        app.MapGet("/health", () => Results.Text(healthyText));
        app.MapGet("/healthz", () => Results.Text(healthyText));
    }
}
// <<< P5 owned
