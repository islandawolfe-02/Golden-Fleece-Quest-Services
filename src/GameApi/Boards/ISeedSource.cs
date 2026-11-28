namespace Academy.Api.Boards;

/// <summary>Gives the seed for a new board. A seam so a test can choose the seed instead of leaving it to luck.</summary>
public interface ISeedSource
{
    int NextSeed();
}
