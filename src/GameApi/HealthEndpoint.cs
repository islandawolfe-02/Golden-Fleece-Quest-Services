namespace Academy.Api;

// >>> P5 owned: O10, game-api no longer has a database, so /health only says the process is up (the supplied
// Plumbing.MapHealth checked the Sessions table). Process-only on purpose (plan row O10): a store outage must not restart this pod.
public static class HealthEndpoint
{
    // shortcut: process-only, so /health says Healthy with the store down; upgrade path: a separate readiness route that checks the store.
    private const string healthyText = "Healthy";

    /// <summary>/health and /healthz: 200 "Healthy" while the process runs.</summary>
    public static void MapHealth(this WebApplication app)
    {
        app.MapGet("/health", () => Results.Text(healthyText)).WithName("Health").Produces<string>(200, "text/plain");
        app.MapGet("/healthz", () => Results.Text(healthyText)).WithName("Healthz").Produces<string>(200, "text/plain");
    }
}
// <<< P5 owned
