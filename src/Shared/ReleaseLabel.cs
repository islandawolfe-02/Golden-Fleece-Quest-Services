namespace Academy.Shared;

/// <summary>Reads the RELEASE_LABEL setting the same way in every service, so one value gives one answer.</summary>
public static class ReleaseLabel
{
    // A build with no label must not claim to be a known-good release.
    private const string defaultLabel = "unknown";

    /// <summary>Returns the trimmed label, or "unknown" when the setting is missing, empty or only spaces.</summary>
    public static string FromSetting(string? configured)
    {
        // An empty value is what Kubernetes gives for `value: ""`; it means "no label".
        if (string.IsNullOrWhiteSpace(configured))
        {
            return defaultLabel;
        }

        // A stray space in a manifest must not reach the header.
        return configured.Trim();
    }
}
