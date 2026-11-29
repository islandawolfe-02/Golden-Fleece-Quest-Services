namespace Academy.Api;

// >>> P5 owned: O9b, HINT_URL is read and checked in one place, like SESSION_STORE_URL and MODEL_URL
/// <summary>Reads and checks the HINT_URL setting: the address of the hint service.</summary>
public static class HintSettings
{
    public const string UrlSettingName = "HINT_URL";

    // Why a default: the hint service is optional for a local run, so a missing setting means its local port (plan 3.1).
    private const string defaultUrl = "http://127.0.0.1:5058";

    /// <summary>Returns the hint service address. Throws, naming the setting, when it is set but is not an absolute http or https URL.</summary>
    public static Uri ReadUrl(IConfiguration config)
    {
        var text = config[UrlSettingName];
        if (string.IsNullOrWhiteSpace(text))
        {
            return new Uri(defaultUrl);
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
// <<< P5 owned
