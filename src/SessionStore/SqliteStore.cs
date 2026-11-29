using Academy.Api;
using Academy.Rules;
using Academy.Shared;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Academy.SessionStore;

// >>> P5 owned: O6, the supplied SqliteStore (src/GameApi/SqliteStore.cs:9-38) rewritten for the wire records
// Same transaction shape as the supplied code: begin, write, SaveChanges, optional injected failure, commit.
// Create and save are now two methods, so a duplicate create and a move for an unknown session can be refused.
/// <summary>
/// Retained sessions in SQLite. Scoped, like GameDb: it must never be captured by a singleton.
/// </summary>
public sealed class SqliteStore(GameDb db)
{
    // SQLite result codes (sqlite.org/rescode.html): 19 is SQLITE_CONSTRAINT; its extended codes 1555 and 2067 are
    // a primary-key violation and a unique violation. Only these mean "that id already exists".
    private const int sqliteConstraintCode = 19;
    private const int sqlitePrimaryKeyCode = 1555;
    private const int sqliteUniqueCode = 2067;

    /// <summary>Returns the stored session, or null when the id is unknown.</summary>
    public async Task<StoredSession?> LoadAsync(string id)
    {
        // Query by key; AsNoTracking because this read is not going to be modified.
        var row = await db.Sessions.AsNoTracking().SingleOrDefaultAsync(s => s.SessionId == id);
        if (row is null)
        {
            return null;
        }

        return SessionMapping.FromRow(row);
    }

    /// <summary>Stores a new session. Returns false, and writes nothing, when the id already exists.</summary>
    public async Task<bool> CreateAsync(StoredSession session, long? seed, bool failAfterWrite)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var exists = await db.Sessions.AnyAsync(s => s.SessionId == session.SessionId);
        if (exists)
        {
            return false;
        }

        db.Sessions.Add(SessionMapping.ToRow(session, seed));
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException error) when (IsDuplicateKey(error))
        {
            // Another request inserted this id between the check above and this write (the primary key refused it).
            // The caller reports 409. The transaction is rolled back when it is disposed.
            // Any other write failure (disk full, readonly, locked) is not caught: it becomes a 500.
            return false;
        }

        ThrowIfRequested(failAfterWrite);
        await transaction.CommitAsync();
        return true;
    }

    /// <summary>
    /// Replaces the stored state and raises the version by one, all in one transaction. Nothing is written when the id is
    /// unknown, the state does not fit the session's board, or expectedVersion (when given) is not the stored version.
    /// </summary>
    public async Task<SaveMoveResult> SaveMoveAsync(string id, GameState state, long? expectedVersion, bool failAfterWrite)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var row = await db.Sessions.SingleOrDefaultAsync(s => s.SessionId == id);
        if (row is null)
        {
            return new SaveMoveResult(SaveMoveOutcome.NotFound);
        }

        // The board is checked here, in the same transaction as the write, so it cannot change between check and write.
        if (!BoardChecks.StateFitsBoard(SessionMapping.FromRow(row).Board, state))
        {
            return new SaveMoveResult(SaveMoveOutcome.StateDoesNotFitBoard);
        }

        if (expectedVersion is not null && expectedVersion != row.Version)
        {
            return new SaveMoveResult(SaveMoveOutcome.StaleVersion);
        }

        row.StateJson = SessionMapping.StateToJson(state);
        row.RaiseVersion();
        try
        {
            // The version is a concurrency token: the UPDATE only matches a row that still has the version read above.
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another request changed the row after it was read here. Nothing of ours was written.
            return new SaveMoveResult(SaveMoveOutcome.StaleVersion);
        }

        ThrowIfRequested(failAfterWrite);
        await transaction.CommitAsync();
        return new SaveMoveResult(SaveMoveOutcome.Saved, SessionMapping.FromRow(row));
    }

    // True only when SQLite refused the row because the primary key (or a unique index) already has it.
    private static bool IsDuplicateKey(DbUpdateException error)
    {
        if (error.InnerException is not SqliteException sqliteError)
        {
            return false;
        }

        return sqliteError.SqliteErrorCode == sqliteConstraintCode
            && (sqliteError.SqliteExtendedErrorCode == sqlitePrimaryKeyCode
                || sqliteError.SqliteExtendedErrorCode == sqliteUniqueCode);
    }

    // Supplied teaching failure: SQL has written the candidate row, but nothing is committed yet.
    private static void ThrowIfRequested(bool failAfterWrite)
    {
        if (failAfterWrite)
        {
            throw new SaveFailure();
        }
    }
}
// <<< P5 owned
