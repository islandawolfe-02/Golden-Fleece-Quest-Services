using Academy.Api;
using Academy.Rules;
using Academy.Shared;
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
    public async Task<bool> CreateAsync(StoredSession session, bool failAfterWrite)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var exists = await db.Sessions.AnyAsync(s => s.SessionId == session.SessionId);
        if (exists)
        {
            return false;
        }

        db.Sessions.Add(SessionMapping.ToRow(session));
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            // Another request inserted this id between the check above and this write (the primary key refused it).
            // The caller reports 409. The transaction is rolled back when it is disposed.
            return false;
        }

        ThrowIfRequested(failAfterWrite);
        await transaction.CommitAsync();
        return true;
    }

    /// <summary>Replaces the stored state. Returns false, and writes nothing, when the id is unknown.</summary>
    public async Task<bool> SaveMoveAsync(string id, GameState state, bool failAfterWrite)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var row = await db.Sessions.SingleOrDefaultAsync(s => s.SessionId == id);
        if (row is null)
        {
            return false;
        }

        row.StateJson = SessionMapping.StateToJson(state);
        await db.SaveChangesAsync();
        ThrowIfRequested(failAfterWrite);
        await transaction.CommitAsync();
        return true;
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
