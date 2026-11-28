namespace Probes;

public class BraceProbe
{
    // Deliberate mistake: an if without braces (expected diagnostic IDE0011).
    public int Pick(bool flag)
    {
        var result = 0;
        if (flag)
            result = 1;
        return result;
    }
}
