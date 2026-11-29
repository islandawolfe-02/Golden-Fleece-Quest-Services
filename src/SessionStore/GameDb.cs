using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

// >>> P5 owned: O6, the supplied persistence classes moved here from src/GameApi/GameDb.cs (lines 9-41), code unchanged
// The namespace stays Academy.Api on purpose: the migration snapshot names the entity Academy.Api.SessionRow,
// so a different namespace would make EF report a model change (plan 1.1).
namespace Academy.Api;

/// <summary>One row of the Sessions table. StateJson holds the whole GameState as JSON text.</summary>
public sealed class SessionRow
{
    public string SessionId { get; set; } = "";
    public string BoardId { get; set; } = "";
    public string StateJson { get; set; } = "";

    // >>> P5 owned: O6, M2 adds two columns. Both are nullable so the previous image can still read and write the table.
    /// <summary>The whole stored board as JSON. Null only on rows written before M2: those are the reference board.</summary>
    public string? BoardJson { get; set; }

    /// <summary>The seed the board was generated from (written from step 8a). Never returned by any API.</summary>
    public long? Seed { get; set; }

    // M3: how many accepted moves this session has had. Rows from before M3 read as 0 (the column default).
    // The private setter means only RaiseVersion can change it (Week 4 C6); EF still reads and writes it.
    /// <summary>The version of the stored session; each accepted move raises it by exactly one.</summary>
    public long Version { get; private set; }

    /// <summary>Adds one to the version. Called only by the store, in the same transaction as the write.</summary>
    public void RaiseVersion()
    {
        Version++;
    }
    // <<< P5 owned
}

/// <summary>
/// Supplied EF Core context (scoped: one per request). The schema decisions below are fixed and
/// match the InitialSessions migration; do not change them in the sessions.
/// </summary>
public sealed class GameDb(DbContextOptions<GameDb> options) : DbContext(options)
{
    public DbSet<SessionRow> Sessions => Set<SessionRow>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<SessionRow>(row =>
        {
            row.ToTable("Sessions");
            row.HasKey(s => s.SessionId);
            row.Property(s => s.BoardId).IsRequired();
            row.Property(s => s.StateJson).IsRequired();
            // M3: the write only succeeds if the row still has the version that was read (compare and swap).
            row.Property(s => s.Version).IsConcurrencyToken();
        });
    }
}

/// <summary>Lets the EF tools build the context at design time (used to author the migration).</summary>
public sealed class GameDbDesignTimeFactory : IDesignTimeDbContextFactory<GameDb>
{
    public GameDb CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<GameDb>().UseSqlite("Data Source=design-time.db").Options);
}
// <<< P5 owned
