namespace Academy.Api.Boards;

/// <summary>
/// The fallback board file cannot be used. <see cref="Code"/> is UNAVAILABLE_FILE (cannot be read) or INVALID_FILE
/// (read, but not a valid board). Thrown at start-up, so the service stops instead of serving a broken board.
/// </summary>
public sealed class BoardFileException : Exception
{
    public const string UnavailableFile = "UNAVAILABLE_FILE";
    public const string InvalidFile = "INVALID_FILE";

    public BoardFileException(string code, string message, Exception? inner = null)
        : base(message, inner)
    {
        Code = code;
    }

    public string Code { get; }
}
