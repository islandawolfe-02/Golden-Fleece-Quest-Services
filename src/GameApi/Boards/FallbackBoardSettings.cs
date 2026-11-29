namespace Academy.Api.Boards;

/// <summary>Reads the FALLBACK_BOARD_FILE setting: where the known-good fallback board is.</summary>
public static class FallbackBoardSettings
{
    public const string SettingName = "FALLBACK_BOARD_FILE";

    // The image and the build output carry the file in a "boards" folder beside the app.
    private static readonly string defaultPath = Path.Combine(AppContext.BaseDirectory, "boards", "fallback-7x7.json");

    public static string ReadPath(IConfiguration config)
    {
        var text = config[SettingName];
        return string.IsNullOrWhiteSpace(text) ? defaultPath : text;
    }
}
