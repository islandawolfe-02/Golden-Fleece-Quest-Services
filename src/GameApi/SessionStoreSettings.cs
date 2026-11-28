namespace Academy.Api;

/// <summary>Reads and checks the SESSION_STORE_URL setting: the address of the session-store service.</summary>
public static class SessionStoreSettings
{
    public const string UrlSettingName = "SESSION_STORE_URL";

    /// <summary>Returns the store's address. Throws, naming the setting, when it is missing or not an absolute URL.</summary>
    public static Uri ReadUrl(IConfiguration config)
    {
        var text = config[UrlSettingName];
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new InvalidOperationException($"{UrlSettingName} is required: set it to the session-store address, for example http://127.0.0.1:5057.");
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
