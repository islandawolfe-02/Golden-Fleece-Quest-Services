using Academy.Api.Boards;

namespace Academy.Api.Tests;

/// <summary>A seed source that always gives the same seed, so the generated board is known before the test runs.</summary>
internal sealed class FixedSeedSource(int seed) : ISeedSource
{
    /// <summary>The seed given to the next new game. A test may change it to prove that stored boards are not regenerated.</summary>
    internal int Seed { get; set; } = seed;

    public int NextSeed()
    {
        return Seed;
    }
}
