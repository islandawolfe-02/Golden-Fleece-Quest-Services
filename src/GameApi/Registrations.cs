using Academy.Api.Boards;

namespace Academy.Api;

/// <summary>
/// Dependency injection: the service collection is the registration list ASP.NET Core uses to
/// supply handler parameters such as IGameRules and ISessionStore.
/// </summary>
public static class Registrations
{
    // The most time one call to the session-store may take. A one-row SQLite read or write takes milliseconds, so
    // two seconds only ends a hung call. Step 11 replaces this with separate read and write limits.
    private const int storeCallTimeoutSeconds = 2;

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
        services.AddHttpClient<ISessionStore, HttpSessionStoreClient>((provider, client) =>
        {
            var config = provider.GetRequiredService<IConfiguration>();
            client.BaseAddress = SessionStoreSettings.ReadUrl(config);
            client.Timeout = TimeSpan.FromSeconds(storeCallTimeoutSeconds);
        });
        // <<< P5 owned

        return services;
    }
}
