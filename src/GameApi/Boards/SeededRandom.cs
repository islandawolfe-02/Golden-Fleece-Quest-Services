namespace Academy.Api.Boards;

/// <summary>A random source built from one whole-number seed: the same seed always gives the same answers.</summary>
public sealed class SeededRandom : IRandomSource
{
    private readonly Random random;

    public SeededRandom(int seed)
    {
        random = new Random(seed);
    }

    public int Next(int upperBoundExclusive)
    {
        return random.Next(upperBoundExclusive);
    }
}
