using Academy.Api;
using Academy.Boards;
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
public sealed class SqliteStore(GameDb db, TimeProvider clock)
{
    // SQLite result codes (sqlite.org/rescode.html): 19 is SQLITE_CONSTRAINT; its extended codes 1555 and 2067 are
    // a primary-key violation and a unique violation. Only these mean "that id already exists".
    private const int sqliteConstraintCode = 19;
    private const int sqlitePrimaryKeyCode = 1555;
    private const int sqliteUniqueCode = 2067;

    // SQLITE_BUSY (5): another connection holds the lock. SQLITE_LOCKED (6): a lock inside this process.
    private const int sqliteBusyCode = 5;
    private const int sqliteLockedCode = 6;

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

    /// <summary>The remembered key with its answer, or null when the key is unknown or older than 24 hours (then it behaves like a new key).</summary>
    public async Task<StoredIdempotency?> FindKeyAsync(string key)
    {
        var cutoff = IdempotencyRules.ExpiryCutoff(clock.GetUtcNow().UtcDateTime);
        var row = await db.IdempotencyKeys.AsNoTracking().SingleOrDefaultAsync(k => k.IdempotencyKey == key && k.CreatedAtUtc >= cutoff);
        if (row is null)
        {
            return null;
        }

        return new StoredIdempotency(row.SessionId, row.BodyHash, row.ResponseStatus, row.ResponseBody, row.ResultVersion);
    }

    /// <summary>
    /// Stores a new session. Writes nothing, and says why, when the id already exists or the database write lock cannot be
    /// had in time (the caller answers 409 or 503).
    /// </summary>
    public async Task<CreateOutcome> CreateAsync(StoredSession session, long? seed, bool failAfterWrite)
    {
        try
        {
            return await CreateInTransactionAsync(session, seed, failAfterWrite);
        }
        // Same reasoning as in SaveMoveAsync: the write lock is taken by the first statement, before anything is written.
        catch (SqliteException error) when (IsBusyOrLocked(error))
        {
            return CreateOutcome.Busy;
        }
        catch (DbUpdateException error) when (error.InnerException is SqliteException inner && IsBusyOrLocked(inner))
        {
            return CreateOutcome.Busy;
        }
    }

    private async Task<CreateOutcome> CreateInTransactionAsync(StoredSession session, long? seed, bool failAfterWrite)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        await TakeWriteLockAsync(session.SessionId);
        var exists = await db.Sessions.AnyAsync(s => s.SessionId == session.SessionId);
        if (exists)
        {
            return CreateOutcome.AlreadyExists;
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
            // Any other write failure (disk full, readonly) is not caught: it becomes a 500.
            return CreateOutcome.AlreadyExists;
        }

        ThrowIfRequested(failAfterWrite);
        await transaction.CommitAsync();
        return CreateOutcome.Created;
    }

    // Takes the database write lock up front. A transaction that first reads and only later writes can be refused the lock
    // after another request got it (SQLITE_BUSY); a first statement that writes waits for it instead (the lock wait of
    // StoreTimings). The statement changes nothing: it sets the id to itself.
    private async Task TakeWriteLockAsync(string id)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE Sessions SET SessionId = SessionId WHERE SessionId = {id}");
    }

    /// <summary>
    /// Replaces the stored state and raises the version by one, all in one transaction. Nothing is written when the id is
    /// unknown, the state does not fit the session's board, or expectedVersion (when given) is not the stored version.
    /// With an idempotency record the key is remembered in the same transaction; a key already stored is replayed (same
    /// request) or refused (another request or session) and nothing is written.
    /// </summary>
    public async Task<SaveMoveResult> SaveMoveAsync(string id, GameState state, long? expectedVersion, bool failAfterWrite, IdempotencyRecord? idempotency = null)
    {
        try
        {
            return await SaveMoveInTransactionAsync(id, state, expectedVersion, failAfterWrite, idempotency);
        }
        // A request that cannot get the database lock in time is not a version mismatch: the lock is taken by the first
        // statement, before anything is written, so nothing was changed and the caller answers 503 STORE_UNAVAILABLE.
        // A real version mismatch stays StaleVersion (412). Any other database error stays a 500.
        catch (SqliteException error) when (IsBusyOrLocked(error))
        {
            return new SaveMoveResult(SaveMoveOutcome.Busy);
        }
        catch (DbUpdateException error) when (error.InnerException is SqliteException inner && IsBusyOrLocked(inner))
        {
            return new SaveMoveResult(SaveMoveOutcome.Busy);
        }
    }

    private async Task<SaveMoveResult> SaveMoveInTransactionAsync(string id, GameState state, long? expectedVersion, bool failAfterWrite, IdempotencyRecord? idempotency)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();

        // The write lock is taken first, so a busy database is reported before anything is read or written.
        await TakeWriteLockAsync(id);
        var row = await db.Sessions.SingleOrDefaultAsync(s => s.SessionId == id);
        if (row is null)
        {
            return new SaveMoveResult(SaveMoveOutcome.NotFound);
        }

        // A key that is already stored decides first, so a replay of an accepted move stays a replay even though the version
        // has moved on since (the replay is the answer to a request that was already done).
        if (idempotency is not null)
        {
            var known = await FindKeyAsync(idempotency.Key);
            if (known is not null)
            {
                var sameRequest = known.SessionId == id && known.BodyHash == idempotency.BodyHash;
                return sameRequest
                    ? new SaveMoveResult(SaveMoveOutcome.Replayed, Replay: known)
                    : new SaveMoveResult(SaveMoveOutcome.KeyReused);
            }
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
        if (idempotency is not null)
        {
            await RememberKeyAsync(row, idempotency);
        }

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

    // Adds the key row to the same transaction as the move. Keys older than 24 hours are deleted here (cleanup on write,
    // no background job); an expired row with this very key goes with them, so the new row cannot collide with it.
    private async Task RememberKeyAsync(SessionRow movedRow, IdempotencyRecord idempotency)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var cutoff = IdempotencyRules.ExpiryCutoff(now);
        // shortcut: no index on CreatedAtUtc, so this delete scans the table; fine for one player with 24 h of keys, add an index (a new migration) if the table ever grows large.
        await db.IdempotencyKeys.Where(k => k.CreatedAtUtc < cutoff).ExecuteDeleteAsync();
        db.IdempotencyKeys.Add(new IdempotencyKeyRow
        {
            IdempotencyKey = idempotency.Key,
            SessionId = movedRow.SessionId,
            BodyHash = idempotency.BodyHash,
            ResponseStatus = idempotency.ResponseStatus,
            ResponseBody = idempotency.ResponseBody,
            ResultVersion = movedRow.Version,
            CreatedAtUtc = now,
        });
    }

    private static bool IsBusyOrLocked(SqliteException error)
    {
        return error.SqliteErrorCode == sqliteBusyCode || error.SqliteErrorCode == sqliteLockedCode;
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
