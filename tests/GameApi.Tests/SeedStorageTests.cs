using System.Net;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Academy.Api.Tests;

/// <summary>
/// Step 8a: the seed of a generated board is stored with the session (owner decision 2026-11-28) and never returned by
/// any response. The stored row is read straight from the store's SQLite file, as the independent check.
/// </summary>
public class SeedStorageTests
{
    private static async Task<long?> ReadStoredSeedAsync(SplitHost host, string id)
    {
        await using var connection = new SqliteConnection($"Data Source={host.DatabasePath};Pooling=False");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Seed FROM Sessions WHERE SessionId = $id";
        command.Parameters.AddWithValue("$id", id);
        var value = await command.ExecuteScalarAsync();
        return value is null or DBNull ? null : (long)value;
    }

    [Fact]
    public async Task New_game_on_random_board_stores_the_seed_with_the_session()
    {
        // Arrange
        await using var host = await SplitHost.StartAsync(seedSource: new FixedSeedSource(KnownBoard.Seed));

        // Act
        var id = await GameCalls.CreateSessionAsync(host, GameCalls.RandomBoardId);
        var storedSeed = await ReadStoredSeedAsync(host, id);

        // Assert: 42 is written out, not read from the code under test.
        Assert.Equal(42L, storedSeed);
    }

    [Fact]
    public async Task New_game_on_reference_board_stores_no_seed()
    {
        // Arrange
        await using var host = await SplitHost.StartAsync(seedSource: new FixedSeedSource(KnownBoard.Seed));

        // Act
        var id = await GameCalls.CreateSessionAsync(host, GameCalls.ReferenceBoardId);
        var storedSeed = await ReadStoredSeedAsync(host, id);

        // Assert: the reference board is fixed, so it has no seed.
        Assert.Null(storedSeed);
    }

    [Fact]
    public async Task No_response_contains_a_seed_field_after_create_get_move_hint_and_internal_get()
    {
        // Arrange
        await using var host = await SplitHost.StartAsync(seedSource: new FixedSeedSource(KnownBoard.Seed));

        // Act: the raw text of every response is kept, so a field anywhere (also nested) would show.
        using var created = await GameCalls.CreateAsync(host, GameCalls.RandomBoardId);
        var createdText = await created.Content.ReadAsStringAsync();
        var id = System.Text.Json.Nodes.JsonNode.Parse(createdText)!["sessionId"]!.GetValue<string>();
        using var got = await host.Game.GetAsync($"/api/sessions/{id}");
        using var moved = await GameCalls.MoveAsync(host, id, "south");
        using var hint = await host.Game.PostAsync($"/api/sessions/{id}/hint", GameCalls.Json("{}"));
        using var internalGet = await host.Store.GetAsync($"/internal/sessions/{id}");

        // Assert
        Assert.Equal(HttpStatusCode.OK, hint.StatusCode); // the hint really ran
        foreach (var text in new[]
        {
            createdText,
            await got.Content.ReadAsStringAsync(),
            await moved.Content.ReadAsStringAsync(),
            await hint.Content.ReadAsStringAsync(),
            await internalGet.Content.ReadAsStringAsync(),
        })
        {
            Assert.DoesNotContain("seed", text, StringComparison.OrdinalIgnoreCase);
        }
    }
}
