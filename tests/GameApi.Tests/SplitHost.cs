extern alias store;
using Academy.Api.Boards;
using Academy.Shared;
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

    // The production numbers, except that a retry waits no time at all, so no test sleeps.
    private static readonly StoreResilienceSettings noDelaySettings = StoreResilienceSettings.Default with { ReadRetryBaseDelay = TimeSpan.Zero };

    // So many requests per window that no test reaches the limit unless it passes its own numbers.
    private static readonly RateLimitRule tooHighToReach = new(1_000_000, TimeSpan.FromSeconds(10));
    private static readonly GameRateLimits unlimited = new() { Moves = tooHighToReach, Hints = tooHighToReach, Reads = tooHighToReach, Starts = tooHighToReach, Handshakes = tooHighToReach };

    private readonly string folder;
    private readonly WebApplicationFactory<StoreProgram> storeFactory;
    private readonly ILoggerProvider? extraLogProvider;
    private readonly ISeedSource? seedSource;
    private readonly StoreResilienceSettings resilience;
    private readonly TimeProvider? clock;
    private readonly HttpMessageHandler hintHandler;
    private readonly GameRateLimits rateLimits;
    private readonly string? collectorUrl;
    private WebApplicationFactory<Program> gameFactory;

    private SplitHost(string folder, WebApplicationFactory<StoreProgram> storeFactory, RecordingHandler recorder, ILoggerProvider? extraLogProvider, ISeedSource? seedSource, StoreResilienceSettings resilience, TimeProvider? clock, HttpMessageHandler hintHandler, GameRateLimits rateLimits, string? collectorUrl)
    {
        this.hintHandler = hintHandler;
        this.rateLimits = rateLimits;
        this.collectorUrl = collectorUrl;
        this.resilience = resilience;
        this.clock = clock;
        this.folder = folder;
        this.storeFactory = storeFactory;
        this.extraLogProvider = extraLogProvider;
        this.seedSource = seedSource;
        Recorder = recorder;
        gameFactory = BuildGameFactory();
        CreateGameClients();
        Store = storeFactory.CreateClient();
    }

    /// <summary>The public side as the browser sees it: plain JSON in and out; the secure channel (ADR 0019) is handled by <see cref="SecureChannelClient"/>. Replaced by <see cref="RestartGameApi"/>.</summary>
    internal HttpClient Game { get; private set; } = null!;

    /// <summary>The same server with no encryption layer, for tests of the secure channel itself (plain bodies, wrong headers, ciphertext).</summary>
    internal HttpClient GameRaw { get; private set; } = null!;

    /// <summary>The browser side of the secure channel behind <see cref="Game"/> (its keys and session id).</summary>
    internal SecureChannelClient Secure { get; private set; } = null!;

    /// <summary>Straight to the session-store, for the independent check of what is stored.</summary>
    internal HttpClient Store { get; }

    /// <summary>The store's SQLite file, so a test can read a stored row directly (the independent check).</summary>
    internal string DatabasePath => Path.Combine(folder, "game.db");

    /// <summary>Every call game-api made to the store.</summary>
    internal RecordingHandler Recorder { get; }

    /// <param name="extraLogProvider">Also receives every log line of game-api.</param>
    /// <param name="seedSource">Chooses the seed of every new random board (a <see cref="FixedSeedSource"/> makes the board known).</param>
    /// <param name="resilience">The store-call timeout, retry and breaker numbers; the default has no retry delay, so no test waits.</param>
    /// <param name="clock">The clock of the circuit breaker; a <see cref="ManualClock"/> lets a test move time without sleeping.</param>
    /// <param name="rateLimits">The rate limit of each public route policy; the default is so high that no test meets it.</param>
    /// <param name="hintHandler">Answers every call game-api makes to the hint service (no hint server is started); the default gives one fixed answer.</param>
    /// <param name="storeLogProvider">Also receives every log line of the session-store.</param>
    /// <param name="collectorUrl">The COLLECTOR_URL setting of game-api (where the action spans are posted); none by default.</param>
    internal static async Task<SplitHost> StartAsync(ILoggerProvider? extraLogProvider = null, ISeedSource? seedSource = null, StoreResilienceSettings? resilience = null, TimeProvider? clock = null, HttpMessageHandler? hintHandler = null, GameRateLimits? rateLimits = null, ILoggerProvider? storeLogProvider = null, string? collectorUrl = null)
    {
        var folder = Path.Combine(Path.GetTempPath(), "gfq-split-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var storeFactory = new WebApplicationFactory<StoreProgram>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("GAME_DB", Path.Combine(folder, "game.db"));
            builder.UseSetting("TRAINING_FAILURES", "1");
            if (storeLogProvider is not null)
            {
                builder.ConfigureTestServices(services => services.AddLogging(logging => logging.AddProvider(storeLogProvider)));
            }
        });

        // The init container's job: apply the migrations before the store serves.
        var exitCode = await StoreMigrateCommand.RunAsync(storeFactory.Services, TextWriter.Null, TextWriter.Null);
        Assert.Equal(0, exitCode);

        var recorder = new RecordingHandler(storeFactory.Server.CreateHandler());
        return new SplitHost(folder, storeFactory, recorder, extraLogProvider, seedSource, resilience ?? noDelaySettings, clock, hintHandler ?? new FixedHintHandler(), rateLimits ?? unlimited, collectorUrl);
    }

    /// <summary>
    /// Stops game-api and starts a new one over the same session-store (a restart). Only the store keeps sessions,
    /// so whatever the new game-api returns was read back from storage.
    /// </summary>
    internal void RestartGameApi()
    {
        Game.Dispose();
        GameRaw.Dispose();
        gameFactory.Dispose();
        gameFactory = BuildGameFactory();
        CreateGameClients();
    }

    private void CreateGameClients()
    {
        Secure = new SecureChannelClient();
        Game = gameFactory.CreateDefaultClient(Secure);
        GameRaw = gameFactory.CreateClient();
    }

    private WebApplicationFactory<Program> BuildGameFactory()
    {
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("SESSION_STORE_URL", storeAddress);
            builder.UseSetting("TRAINING_FAILURES", "1");
            builder.UseSetting("FALLBACK_BOARD_FILE", TestFiles.RealFallbackBoardFile());
            if (collectorUrl is not null)
            {
                builder.UseSetting("COLLECTOR_URL", collectorUrl);
            }

            builder.ConfigureTestServices(services =>
            {
                services.AddHttpClient<ISessionStore, HttpSessionStoreClient>().ConfigurePrimaryHttpMessageHandler(() => Recorder);
                // No real hint server is started: every hint request gets the handler's answer, so a hint call is deterministic.
                services.AddHttpClient<HintClient>().ConfigurePrimaryHttpMessageHandler(() => hintHandler);
                if (extraLogProvider is not null)
                {
                    services.AddLogging(logging => logging.AddProvider(extraLogProvider));
                }

                if (seedSource is not null)
                {
                    services.AddSingleton(seedSource);
                }

                services.AddSingleton(resilience);
                services.AddSingleton(rateLimits);
                if (clock is not null)
                {
                    services.AddSingleton(clock);
                }
            });
        });
    }

    private sealed class FixedHintHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var reply = new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent("{\"advice\":\"east\"}", System.Text.Encoding.UTF8, "application/json"),
            };
            return Task.FromResult(reply);
        }
    }

    public async ValueTask DisposeAsync()
    {
        Game.Dispose();
        GameRaw.Dispose();
        Store.Dispose();
        await gameFactory.DisposeAsync();
        await storeFactory.DisposeAsync();
        // shortcut: pooled SQLite connections are not cleared before the delete (fine on Linux in WSL; clear all pools first if the tests ever run on Windows).
        Directory.Delete(folder, recursive: true);
    }
}
