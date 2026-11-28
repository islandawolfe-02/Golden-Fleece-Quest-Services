namespace Academy.Shared;

/// <summary>Error body: { "code", "message", "requestId" }. Never contains a stack trace.</summary>
public sealed record ErrorBody(string Code, string Message, string RequestId);
