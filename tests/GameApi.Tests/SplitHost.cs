extern alias store;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;
using StoreMigrateCommand = store::Academy.SessionStore.MigrateCommand;
using StoreProgram = store::Program;

namespace Academy.Api.Tests;

/// <summary>
/// The whole split in one process: the real session-store host on a new temporary SQLite file, and the real game-api
/// host whose store client is wired to it (no network). Dispose deletes the file.
/// </summary>
internal sealed class SplitHost : IAsyncDisposable
{
    // Any absolute address works: the handler below answers every request, so nothing is ever sent to the network.
    private const string storeAddress = "http://session-store.test";

    private readonly string folder;
    private readonly WebApplicationFactory<StoreProgram> storeFactory;
    private readonly WebApplicationFactory<Program> gameFactory;

    private SplitHost(string folder, WebApplicationFactory<StoreProgram> storeFactory, WebApplicationFactory<Program> gameFactory, RecordingHandler recorder)
    {
        this.folder = folder;
        this.storeFactory = storeFactory;
        this.gameFactory = gameFactory;
        Recorder = recorder;
        Game = gameFactory.CreateClient();
        Store = storeFactory.CreateClient();
    }

    /// <summary>The public side: what the browser would call.</summary>
    internal HttpClient Game { get; }

    /// <summary>Straight to the session-store, for the independent check of what is stored.</summary>
    internal HttpClient Store { get; }

    /// <summary>Every call game-api made to the store.</summary>
    internal RecordingHandler Recorder { get; }

    internal static async Task<SplitHost> StartAsync(ILoggerProvider? extraLogProvider = null)
    {
        var folder = Path.Combine(Path.GetTempPath(), "gfq-split-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var storeFactory = new WebApplicationFactory<StoreProgram>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("GAME_DB", Path.Combine(folder, "game.db"));
            builder.UseSetting("TRAINING_FAILURES", "1");
        });

        // The init container's job: apply the migrations before the store serves.
        var exitCode = await StoreMigrateCommand.RunAsync(storeFactory.Services, TextWriter.Null, TextWriter.Null);
        Assert.Equal(0, exitCode);

        var recorder = new RecordingHandler(storeFactory.Server.CreateHandler());
        var gameFactory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("SESSION_STORE_URL", storeAddress);
            builder.UseSetting("TRAINING_FAILURES", "1");
            builder.ConfigureTestServices(services =>
            {
                services.AddHttpClient<ISessionStore, HttpSessionStoreClient>().ConfigurePrimaryHttpMessageHandler(() => recorder);
                if (extraLogProvider is not null)
                {
                    services.AddLogging(logging => logging.AddProvider(extraLogProvider));
                }
            });
        });

        return new SplitHost(folder, storeFactory, gameFactory, recorder);
    }

    public async ValueTask DisposeAsync()
    {
        Game.Dispose();
        Store.Dispose();
        await gameFactory.DisposeAsync();
        await storeFactory.DisposeAsync();
        // shortcut: pooled SQLite connections are not cleared before the delete (fine on Linux in WSL; clear all pools first if the tests ever run on Windows).
        Directory.Delete(folder, recursive: true);
    }
}
