namespace Academy.Api;

// >>> P5 owned: step 15, the request bodies written out as types so the OpenAPI document can show them
// The routes read their bodies by hand (the supplied parser), so these records are never used to bind a request.
/// <summary>Body of POST /api/sessions: which board to play.</summary>
public sealed record StartGameBody(string BoardId);

/// <summary>Body of POST /api/sessions/{id}/actions: one move, for example type "move" and direction "east".</summary>
public sealed record MoveBody(string Type, string Direction);
// <<< P5 owned
