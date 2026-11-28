using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Academy.SessionStore.Tests;

/// <summary>
/// A session-store host on a new temporary SQLite file. Dispose deletes the file.
/// </summary>
internal sealed class StoreHost : IAsyncDisposable
{
    private readonly string folder;
    private readonly WebApplicationFactory<Program> factory;

    private StoreHost(string folder, WebApplicationFactory<Program> factory, string databasePath)
    {
        this.folder = folder;
        this.factory = factory;
        DatabasePath = databasePath;
        Client = factory.CreateClient();
    }

    internal string DatabasePath { get; }

    internal HttpClient Client { get; }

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
        var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("GAME_DB", databasePath);
            builder.UseSetting("TRAINING_FAILURES", trainingFailuresSetting);
            builder.UseSetting("RELEASE_LABEL", releaseLabelSetting);
        });
        return new StoreHost(folder, factory, databasePath);
    }

    /// <summary>Starts a host and applies the migrations, the way the init container does before the service runs.</summary>
    internal static async Task<StoreHost> StartMigratedAsync(bool trainingFailures)
    {
        var host = Start(trainingFailures);
        var exitCode = await MigrateCommand.RunAsync(host.Services, TextWriter.Null, TextWriter.Null);
        Assert.Equal(0, exitCode);
        return host;
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await factory.DisposeAsync();
        Directory.Delete(folder, recursive: true);
    }
}
