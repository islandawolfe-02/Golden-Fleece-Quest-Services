using Academy.Api.Boards;
using Academy.Rules;
using Academy.Shared;

namespace Academy.Api;

/// <summary>
/// Starts a new game: picks the board for the requested board id and makes the session that holds it.
/// "reference" is the fixed 3 by 3 board; "random-7x7" is generated from a fresh seed. The seed is written to the log
/// with the request id and session id, and is never part of the session that the API returns.
/// </summary>
public sealed class StartGameService(IGameRules rules, BoardGenerator generator, ISeedSource seeds, ILogger<StartGameService> logger)
{
    /// <summary>Returns the new session (not stored yet) with its seed (null for the reference board), or null when the board id is unknown (nothing is made or logged).</summary>
    public StartedGame? Start(string boardId, string requestId)
    {
        if (boardId == ReferenceBoard.Id)
        {
            return new StartedGame(NewSession(boardId, ReferenceBoard.Value), Seed: null);
        }

        if (boardId == BoardGenerator.BoardId)
        {
            var seed = seeds.NextSeed();
            var session = NewSession(boardId, generator.Generate(seed));
            logger.LogInformation("New game on {BoardId} generated from seed {Seed} for request {RequestId}, session {SessionId}",
                boardId, seed, requestId, session.SessionId);
            return new StartedGame(session, seed);
        }

        return null;
    }

    private Session NewSession(string boardId, Board board)
    {
        return new Session(Guid.NewGuid().ToString("N"), boardId, rules.Start(board), board);
    }
}

/// <summary>A new session and the seed its board came from. The seed goes to the store and the log, never to the client.</summary>
public sealed record StartedGame(Session Session, int? Seed);
