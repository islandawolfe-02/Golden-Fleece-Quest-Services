using Academy.Api.Boards;
using Academy.Api.SecureChannel;
using Academy.Shared;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Academy.Api;

/// <summary>
/// Dependency injection: the service collection is the registration list ASP.NET Core uses to
/// supply handler parameters such as IGameRules and ISessionStore.
/// </summary>
public static class Registrations
{
    public static IServiceCollection AddGameServices(this IServiceCollection services)
    {
        // Supplied plumbing: one request gate (serialises this single training host's requests)
        // and the TRAINING_FAILURES switch.
        services.AddSingleton<RequestGate>();
        // >>> P5 owned: O5, read when first needed, so the final configuration (including test overrides) is used
        services.AddSingleton(provider =>
        {
            var config = provider.GetRequiredService<IConfiguration>();
            return new TrainingFailures(config["TRAINING_FAILURES"] == "1");
        });
        // <<< P5 owned

        services.AddSingleton<IGameRules, GameRules>();

        // >>> P5 owned: O7, new games on the random board: a seed source, the generator and the use case
        services.AddSingleton<FallbackBoardHolder>();
        services.AddSingleton<ISeedSource, RandomSeedSource>();
        services.AddSingleton(provider =>
        {
            var fallback = provider.GetRequiredService<FallbackBoardHolder>().Board
                ?? throw new InvalidOperationException("The fallback board was not loaded at start-up.");
            return new BoardGenerator(fallback, provider.GetRequiredService<ILogger<BoardGenerator>>(), seed => new SeededRandom(seed));
        });
        services.AddSingleton<StartGameService>();
        // <<< P5 owned

        // >>> P5 owned: O8, the rate limit of each public route policy (the numbers are in GameRateLimits; a test replaces them)
        services.TryAddSingleton(GameRateLimits.Default);
        services.AddRateLimiter(_ => { });
        services.AddOptions<RateLimiterOptions>().Configure<GameRateLimits>((options, limits) =>
        {
            options.RejectWithTooManyRequests();
            options.AddFixedPolicy(RatePolicies.Moves, limits.Moves);
            options.AddFixedPolicy(RatePolicies.Hints, limits.Hints);
            options.AddFixedPolicy(RatePolicies.Reads, limits.Reads);
            options.AddFixedPolicy(RatePolicies.Starts, limits.Starts);
            options.AddFixedPolicy(RatePolicies.Handshakes, limits.Handshakes);
        });
        // <<< P5 owned

        // >>> P5 owned: ADR 0019, the keys of the secure sessions live in this table, in memory only
        services.AddSingleton(provider => new SecureSessionTable(provider.GetRequiredService<TimeProvider>()));
        // <<< P5 owned

        // >>> P5 owned: O5, the supplied STORE switch (memory, traced, sqlite) is replaced by the one real store:
        // the session-store service, reached over HTTP at SESSION_STORE_URL.
        services.TryAddSingleton(StoreResilienceSettings.Default);
        services.TryAddSingleton(TimeProvider.System);
        services.AddHttpClient<ISessionStore, HttpSessionStoreClient>((provider, client) =>
        {
            var config = provider.GetRequiredService<IConfiguration>();
            client.BaseAddress = SessionStoreSettings.ReadUrl(config);
            // The last backstop, derived from the pipeline numbers (see StoreResilienceSettings.BackstopTimeout).
            client.Timeout = provider.GetRequiredService<StoreResilienceSettings>().BackstopTimeout;
            // Step 16a: no answer body of the store is buffered beyond the same limit the error reader uses.
            client.MaxResponseContentBufferSize = StoreErrors.MaximumBodyBytes;
        }).AddStoreResilience();
        // <<< P5 owned

        return services;
    }
}
