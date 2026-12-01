using Academy.Api.SecureChannel;
using Xunit;

namespace Academy.Api.Tests;

/// <summary>ADR 0019: the in-memory table of secure sessions (30 minutes idle, at most 1000, the least recently used goes first). A manual clock, no sleeps.</summary>
public class SecureSessionTableTests
{
    private static readonly SecureKeys someKeys = new(new byte[32], new byte[32]);

    [Fact]
    public void A_session_unused_for_more_than_30_minutes_is_gone_but_one_used_at_30_minutes_is_kept()
    {
        var clock = new ManualClock();
        var table = new SecureSessionTable(clock);
        table.Add("a", someKeys);

        clock.Advance(TimeSpan.FromMinutes(30));
        Assert.True(table.TryUse("a", out _));
        clock.Advance(TimeSpan.FromMinutes(30) + TimeSpan.FromSeconds(1));

        Assert.False(table.TryUse("a", out _));
        Assert.Equal(0, table.Count);
    }

    [Fact]
    public void Using_a_session_starts_its_idle_time_again()
    {
        var clock = new ManualClock();
        var table = new SecureSessionTable(clock);
        table.Add("a", someKeys);

        clock.Advance(TimeSpan.FromMinutes(20));
        Assert.True(table.TryUse("a", out _));
        clock.Advance(TimeSpan.FromMinutes(20));

        Assert.True(table.TryUse("a", out _)); // 40 minutes since the start, but only 20 idle
    }

    [Fact]
    public void When_full_the_least_recently_used_session_is_dropped()
    {
        var table = new SecureSessionTable(new ManualClock(), capacity: 3);
        table.Add("a", someKeys);
        table.Add("b", someKeys);
        table.Add("c", someKeys);
        Assert.True(table.TryUse("a", out _)); // "b" is now the one used longest ago

        table.Add("d", someKeys);

        Assert.Equal(3, table.Count);
        Assert.False(table.TryUse("b", out _));
        Assert.True(table.TryUse("a", out _));
        Assert.True(table.TryUse("c", out _));
        Assert.True(table.TryUse("d", out _));
    }

    [Fact]
    public void The_default_capacity_is_1000()
    {
        Assert.Equal(1000, SecureSessionTable.DefaultCapacity);
    }

    [Fact]
    public void When_full_expired_sessions_are_dropped_before_any_active_one()
    {
        var clock = new ManualClock();
        var table = new SecureSessionTable(clock, capacity: 3);
        table.Add("active", someKeys);
        table.Add("old1", someKeys);
        table.Add("old2", someKeys);
        clock.Advance(TimeSpan.FromMinutes(20));
        Assert.True(table.TryUse("active", out _)); // "active" is fresh at minute 20
        clock.Advance(TimeSpan.FromMinutes(11)); // minute 31: the two others are expired, "active" is 11 idle

        table.Add("new", someKeys);

        Assert.Equal(2, table.Count);
        Assert.True(table.TryUse("active", out _));
        Assert.True(table.TryUse("new", out _));
    }

    [Fact]
    public void Looking_a_session_up_without_Touch_does_not_restart_its_idle_time()
    {
        var clock = new ManualClock();
        var table = new SecureSessionTable(clock);
        table.Add("a", someKeys);

        clock.Advance(TimeSpan.FromMinutes(20));
        Assert.True(table.TryPeek("a", out _)); // a failed request would stop here
        clock.Advance(TimeSpan.FromMinutes(11));

        Assert.False(table.TryPeek("a", out _)); // 31 minutes since the last real use
    }

    [Fact]
    public void Touch_restarts_the_idle_time()
    {
        var clock = new ManualClock();
        var table = new SecureSessionTable(clock);
        table.Add("a", someKeys);

        clock.Advance(TimeSpan.FromMinutes(20));
        table.Touch("a");
        clock.Advance(TimeSpan.FromMinutes(20));

        Assert.True(table.TryPeek("a", out _));
    }
}
