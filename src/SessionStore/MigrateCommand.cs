using Academy.Api;
using Microsoft.EntityFrameworkCore;

namespace Academy.SessionStore;

/// <summary>
/// The explicit migration step (dotnet SessionStore.dll --migrate): MigrateAsync, never EnsureCreated.
/// Same messages as the supplied Plumbing.MigrateAsync. Returns the process exit code.
/// </summary>
public static class MigrateCommand
{
    private const int missingDatabaseExitCode = 2;

    public static async Task<int> RunAsync(IServiceProvider services, TextWriter output, TextWriter error)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetService<GameDb>();
        if (db is null)
        {
            await error.WriteLineAsync("--migrate needs GAME_DB=<absolute path>.");
            return missingDatabaseExitCode;
        }

        var pending = (await db.Database.GetPendingMigrationsAsync()).ToList();
        await db.Database.MigrateAsync();
        var applied = await db.Database.GetAppliedMigrationsAsync();
        if (pending.Count == 0)
        {
            await output.WriteLineAsync($"No pending migrations. Applied: {string.Join(", ", applied)}");
        }
        else
        {
            await output.WriteLineAsync($"Applied migrations: {string.Join(", ", pending)}");
        }

        await output.WriteLineAsync($"Database: {db.Database.GetDbConnection().DataSource}");
        return 0;
    }
}
