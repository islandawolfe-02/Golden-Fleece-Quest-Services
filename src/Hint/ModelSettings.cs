namespace Academy.Hint;

/// <summary>Reads and checks the MODEL_URL setting: the address of the model, or of the egress gateway in front of it.</summary>
public static class ModelSettings
{
    public const string UrlSettingName = "MODEL_URL";

    /// <summary>Returns the model address. Throws, naming the setting, when it is missing or not an absolute http or https URL.</summary>
    public static Uri ReadUrl(IConfiguration config)
    {
        var text = config[UrlSettingName];
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new InvalidOperationException($"{UrlSettingName} is required: set it to the model or egress gateway address, for example http://127.0.0.1:5056.");
        }

        // On Linux "/relative/path" is read as a file:// address, so the scheme is checked too.
        if (!Uri.TryCreate(text, UriKind.Absolute, out var url)
            || (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps))
        {
            throw new InvalidOperationException($"{UrlSettingName} is not an http or https URL: '{text}'.");
        }

        return url;
    }
}
