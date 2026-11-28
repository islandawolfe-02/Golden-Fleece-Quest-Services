using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Academy.SessionStore.Tests;

/// <summary>
/// A session-store host on a new temporary SQLite file. Dispose deletes the file.
/// </summary>
internal sealed class StoreHost : IAsyncDisposable
{
    private readonly string folder;
    private readonly string? trainingFailuresSetting;
    private readonly string? releaseLabelSetting;
    private WebApplicationFactory<Program> factory;

    private StoreHost(string folder, string databasePath, string? trainingFailuresSetting, string? releaseLabelSetting)
    {
        this.folder = folder;
        this.trainingFailuresSetting = trainingFailuresSetting;
        this.releaseLabelSetting = releaseLabelSetting;
        DatabasePath = databasePath;
        factory = BuildFactory(databasePath, trainingFailuresSetting, releaseLabelSetting);
        Client = factory.CreateClient();
    }

    internal string DatabasePath { get; }

    internal HttpClient Client { get; private set; }

    internal IServiceProvider Services => factory.Services;

    /// <summary>Starts a host. trainingFailures turns on the store's own TRAINING_FAILURES switch.</summary>
    internal static StoreHost Start(bool trainingFailures)
    {
        return StartWithSetting(trainingFailures ? "1" : "0");
    }

    /// <summary>Starts a migrated host that never sets TRAINING_FAILURES (the default of a real deployment).</summary>
    internal static async Task<StoreHost> StartMigratedWithoutTrainingFailuresSettingAsync()
    {
        var host = StartWithSetting(null);
        var exitCode = await MigrateCommand.RunAsync(host.Services, TextWriter.Null, TextWriter.Null);
        Assert.Equal(0, exitCode);
        return host;
    }

    /// <summary>Starts a host with RELEASE_LABEL set to the given text (the response header reports it).</summary>
    internal static StoreHost StartWithReleaseLabel(string releaseLabel)
    {
        return StartWithSetting("0", releaseLabel);
    }

    private static StoreHost StartWithSetting(string? trainingFailuresSetting, string? releaseLabelSetting = null)
    {
        var folder = Path.Combine(Path.GetTempPath(), "gfq-store-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var databasePath = Path.Combine(folder, "game.db");
        return new StoreHost(folder, databasePath, trainingFailuresSetting, releaseLabelSetting);
    }

    private static WebApplicationFactory<Program> BuildFactory(string databasePath, string? trainingFailuresSetting, string? releaseLabelSetting)
    {
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("GAME_DB", databasePath);
            builder.UseSetting("TRAINING_FAILURES", trainingFailuresSetting);
            builder.UseSetting("RELEASE_LABEL", releaseLabelSetting);
        });
    }

    /// <summary>Starts a host and applies the migrations, the way the init container does before the service runs.</summary>
    internal static async Task<StoreHost> StartMigratedAsync(bool trainingFailures)
    {
        var host = Start(trainingFailures);
        var exitCode = await MigrateCommand.RunAsync(host.Services, TextWriter.Null, TextWriter.Null);
        Assert.Equal(0, exitCode);
        return host;
    }

    /// <summary>Stops the service and starts a new one on the same database file, as a pod restart does.</summary>
    internal async Task RestartAsync()
    {
        Client.Dispose();
        await factory.DisposeAsync();
        SqliteConnection.ClearAllPools();
        factory = BuildFactory(DatabasePath, trainingFailuresSetting, releaseLabelSetting);
        Client = factory.CreateClient();
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await factory.DisposeAsync();
        Directory.Delete(folder, recursive: true);
    }
}
