using System.Data.Common;
using Academy.Api;
using Microsoft.EntityFrameworkCore;

namespace Academy.SessionStore;

/// <summary>
/// /health and /healthz: the check queries the Sessions table, so a reachable process with a missing
/// schema returns 503 (moved from the supplied Plumbing.cs, narrowed to database errors).
/// </summary>
public static class HealthEndpoint
{
    private const string healthyText = "Healthy";
    private const string unhealthyText = "Unhealthy: Sessions table unavailable (apply --migrate)";

    public static void MapHealth(this WebApplication app)
    {
        app.MapGet("/health", CheckAsync);
        app.MapGet("/healthz", CheckAsync);
    }

    private static async Task<IResult> CheckAsync(GameDb db)
    {
        try
        {
            await db.Sessions.AsNoTracking().AnyAsync();
            return Results.Text(healthyText);
        }
        catch (DbException)
        {
            return Results.Text(unhealthyText, statusCode: 503);
        }
    }
}
