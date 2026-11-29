namespace Academy.Hint;

/// <summary>/health and /healthz: 200 "Healthy" while the process runs. The hint service has no storage to check.</summary>
public static class HealthEndpoint
{
    private const string healthyText = "Healthy";

    public static void MapHealth(this WebApplication app)
    {
        app.MapGet("/health", () => Results.Text(healthyText)).WithName("Health").Produces<string>(200, "text/plain");
        app.MapGet("/healthz", () => Results.Text(healthyText)).WithName("Healthz").Produces<string>(200, "text/plain");
    }
}
