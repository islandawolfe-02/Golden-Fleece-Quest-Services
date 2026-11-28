namespace Academy.Api.Boards;

/// <summary>
/// Where the board generator gets its choices. One method, so a test can hand in a fixed answer and the real game
/// can hand in a seeded one. The pure rules never see this: randomness stays outside them (ADR 0008).
/// </summary>
public interface IRandomSource
{
    /// <summary>A whole number from 0 up to, but not including, <paramref name="upperBoundExclusive"/>.</summary>
    int Next(int upperBoundExclusive);
}
