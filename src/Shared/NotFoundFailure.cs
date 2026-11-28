namespace Academy.Shared;

/// <summary>A session that was expected to exist is gone; the error middleware maps it to 404 NOT_FOUND.</summary>
public sealed class NotFoundFailure(string message) : Exception(message)
{
}
