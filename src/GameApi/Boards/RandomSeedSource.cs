namespace Academy.Api.Boards;

/// <summary>The real seed source: an unpredictable whole number for every new game.</summary>
public sealed class RandomSeedSource : ISeedSource
{
    public int NextSeed()
    {
        return Random.Shared.Next();
    }
}
