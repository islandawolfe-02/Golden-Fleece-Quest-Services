namespace Academy.Api.SecureChannel;

/// <summary>
/// The derived keys of every live secure session, in memory only (ADR 0019). A session expires 30 minutes after its last use, and at
/// most 1000 are kept: when full, expired ones are dropped first, then the one used longest ago. A restart forgets all of them (the browser re-handshakes).
/// shortcut: one replica only; with more replicas this would need a shared store or sticky routing.
/// </summary>
public sealed class SecureSessionTable(TimeProvider clock, int capacity = SecureSessionTable.DefaultCapacity)
{
    // Why 1000: each record is two 32-byte keys, so the table stays well under 1 MB, and no demo has more players than that.
    public const int DefaultCapacity = 1000;

    // Why 30 minutes: long enough for a play session, short enough that an abandoned page does not hold keys for hours.
    public static readonly TimeSpan IdleTimeout = TimeSpan.FromMinutes(30);

    private readonly object gate = new();
    private readonly Dictionary<string, Entry> entries = new();
    private long useCounter; // orders uses exactly, even when two happen at the same clock tick

    private sealed class Entry(SecureKeys keys, DateTimeOffset lastUsed, long order)
    {
        public SecureKeys Keys { get; } = keys;
        public DateTimeOffset LastUsed { get; set; } = lastUsed;
        public long Order { get; set; } = order;
    }

    public int Count
    {
        get { lock (gate) { return entries.Count; } }
    }

    /// <summary>Stores the keys of a new session, first dropping the least recently used one when the table is full.</summary>
    public void Add(string secureSessionId, SecureKeys keys)
    {
        lock (gate)
        {
            if (entries.Count >= capacity)
            {
                // Expired keys go first; once they are gone a flood can still push out the longest-idle live session (a nuisance, not a key leak).
                var now = clock.GetUtcNow();
                var expiredIds = new List<string>();
                foreach (var pair in entries)
                {
                    if (now - pair.Value.LastUsed > IdleTimeout)
                    {
                        expiredIds.Add(pair.Key);
                    }
                }

                foreach (var expiredId in expiredIds)
                {
                    entries.Remove(expiredId);
                }
            }

            if (entries.Count >= capacity)
            {
                var oldest = entries.MinBy(pair => pair.Value.Order).Key;
                entries.Remove(oldest);
            }

            entries[secureSessionId] = new Entry(keys, clock.GetUtcNow(), ++useCounter);
        }
    }

    /// <summary>The keys of a live session, or false when it is unknown or expired. It does NOT restart the idle time: call Touch once the request is proven genuine.</summary>
    public bool TryPeek(string secureSessionId, out SecureKeys keys)
    {
        lock (gate)
        {
            if (entries.TryGetValue(secureSessionId, out var entry))
            {
                if (clock.GetUtcNow() - entry.LastUsed <= IdleTimeout)
                {
                    keys = entry.Keys;
                    return true;
                }

                entries.Remove(secureSessionId);
            }
        }

        keys = null!;
        return false;
    }

    /// <summary>Starts the idle time again (only after a successful decrypt, so failed requests cannot keep a session alive).</summary>
    public void Touch(string secureSessionId)
    {
        lock (gate)
        {
            if (entries.TryGetValue(secureSessionId, out var entry))
            {
                entry.LastUsed = clock.GetUtcNow();
                entry.Order = ++useCounter;
            }
        }
    }

    /// <summary>Peek then Touch in one step.</summary>
    public bool TryUse(string secureSessionId, out SecureKeys keys)
    {
        if (!TryPeek(secureSessionId, out keys))
        {
            return false;
        }

        Touch(secureSessionId);
        return true;
    }
}
