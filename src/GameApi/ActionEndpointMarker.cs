namespace Academy.Api;

// >>> P5 owned: step 14a, a move is recognised by the endpoint that routing matched, not by re-reading the path text
/// <summary>
/// A label on the move endpoint (POST /api/sessions/{id}/actions). The request gate and the action telemetry ask for it,
/// because routing ignores the case of the path and a trailing slash, so /Actions and /actions/ reach the same handler and
/// must be treated as the same move.
/// </summary>
public sealed class ActionEndpointMarker
{
    public static readonly ActionEndpointMarker Instance = new();

    private ActionEndpointMarker()
    {
    }
}
// <<< P5 owned
