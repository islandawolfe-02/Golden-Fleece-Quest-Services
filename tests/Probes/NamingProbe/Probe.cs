namespace Probes;

public class NamingProbe
{
    // Deliberate mistake: a method name that is not PascalCase (expected diagnostic IDE1006).
    public int pick()
    {
        return 1;
    }
}
