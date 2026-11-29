using Academy.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Academy.SessionStore;

/// <summary>
/// Dependency injection for the session-store: the registration list ASP.NET Core uses to supply handler parameters.
/// </summary>
public static class Registrations
{
    // How long a request waits for the database write lock before it gives up (and the caller answers 412). Saving one
    // row takes milliseconds, so five seconds only ends a request stuck behind a hung writer.
    private const int databaseLockWaitSeconds = 5;

    public static IServiceCollection AddSessionStore(this IServiceCollection services, IConfiguration config)
    {
        // The clock for key expiry. A test replaces it; TryAdd keeps an earlier registration.
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton(new TrainingFailures(config["TRAINING_FAILURES"] == "1"));

        // Without GAME_DB nothing is registered, so --migrate can say what is missing (exit 2).
        var configuredPath = config["GAME_DB"];
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            var path = Path.GetFullPath(configuredPath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            // GameDb and SqliteStore are scoped: one per request.
            services.AddDbContext<GameDb>(options => options.UseSqlite($"Data Source={path};Default Timeout={databaseLockWaitSeconds}"));
            services.AddScoped<SqliteStore>();
        }

        return services;
    }
}
