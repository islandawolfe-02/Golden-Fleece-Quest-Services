using Academy.Api.Boards;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Academy.Api;

/// <summary>
/// Dependency injection: the service collection is the registration list ASP.NET Core uses to
/// supply handler parameters such as IGameRules and ISessionStore.
/// </summary>
public static class Registrations
{
    // The HttpClient's own limit is only a last backstop. The pipeline's timeouts (1 s a read try, 3.5 s all read tries,
    // 2 s a write) fire first; this must stay above the longest of them, or it would cut a retrying read short.
    private const int storeBackstopTimeoutSeconds = 10;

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

        // >>> P5 owned: O5, the supplied STORE switch (memory, traced, sqlite) is replaced by the one real store:
        // the session-store service, reached over HTTP at SESSION_STORE_URL.
        services.TryAddSingleton(StoreResilienceSettings.Default);
        services.TryAddSingleton(TimeProvider.System);
        services.AddHttpClient<ISessionStore, HttpSessionStoreClient>((provider, client) =>
        {
            var config = provider.GetRequiredService<IConfiguration>();
            client.BaseAddress = SessionStoreSettings.ReadUrl(config);
            client.Timeout = TimeSpan.FromSeconds(storeBackstopTimeoutSeconds);
        }).AddStoreResilience();
        // <<< P5 owned

        return services;
    }
}
