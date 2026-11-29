namespace Academy.Hint;

/// <summary>The fixed words of a hint answer, named once so no text is repeated in the code or the tests.</summary>
public static class HintReasons
{
    /// <summary>Source of advice that passed validation.</summary>
    public const string SourceModel = "model";

    /// <summary>Source of the deterministic advice used when the model's answer cannot be used.</summary>
    public const string SourceFallback = "fallback";

    /// <summary>The model answered, but the answer failed validation.</summary>
    public const string Validation = "validation";

    /// <summary>The model did not answer in time.</summary>
    public const string Timeout = "timeout";

    /// <summary>The model could not be reached at all.</summary>
    public const string Unavailable = "unavailable";
}
