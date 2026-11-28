namespace Probes;

public class NullableProbe
{
    // Deliberate mistake: null assigned to a non-nullable string (expected diagnostic CS8600).
    public string Name = GetNull();

    private static string GetNull()
    {
        string? maybe = null;
        string definitely = maybe;
        return definitely;
    }
}
