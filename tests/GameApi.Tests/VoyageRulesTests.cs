using Academy.Rules;
using Academy.Shared;
using Xunit;

namespace Academy.Api.Tests;

/// <summary>Step 21: the pure crash rule. Literal values; the boards are tiny and written out here.</summary>
public class VoyageRulesTests
{
    private static readonly Board generated = new("random-7x7", "Generated", 3, 3, new Position(0, 0), [new Position(1, 1)], [], new Position(2, 2), 6);
    private static readonly GameState atStart = new(new Position(0, 0), 5, 10, ["t1"], "playing");

    private static MoveResult Refused(string reason) => new(false, reason, atStart);

    [Fact]
    public void Illegal_move_on_a_generated_board_is_a_crash()
    {
        Assert.True(VoyageRules.IsCrash(generated, Refused("ILLEGAL_ACTION")));
    }

    [Fact]
    public void Illegal_move_on_the_reference_board_is_not_a_crash()
    {
        Assert.False(VoyageRules.IsCrash(ReferenceBoard.Value, Refused("ILLEGAL_ACTION")));
    }

    [Theory]
    [InlineData("GAME_COMPLETE")]
    [InlineData("INVALID_REQUEST")]
    public void Other_refusals_are_not_a_crash(string reason)
    {
        Assert.False(VoyageRules.IsCrash(generated, Refused(reason)));
    }

    [Fact]
    public void Accepted_move_is_not_a_crash()
    {
        Assert.False(VoyageRules.IsCrash(generated, new MoveResult(true, null, atStart)));
    }

    [Fact]
    public void Wreck_keeps_everything_but_the_status()
    {
        var wrecked = VoyageRules.Wreck(atStart);

        Assert.Equal("lost", wrecked.Status);
        Assert.Equal(new Position(0, 0), wrecked.Position);
        Assert.Equal(5, wrecked.MovesRemaining);
        Assert.Equal(10, wrecked.Score);
        Assert.Equal(["t1"], wrecked.Collected);
        Assert.Equal("playing", atStart.Status);
    }

    [Theory]
    [InlineData(0, 0, "north", "EDGE")]
    [InlineData(0, 0, "west", "EDGE")]
    [InlineData(2, 2, "east", "EDGE")]
    [InlineData(2, 2, "south", "EDGE")]
    [InlineData(1, 0, "south", "WALL")]
    [InlineData(0, 1, "east", "WALL")]
    [InlineData(0, 0, "east", "WALL")] // lands on y = 0, still inside
    [InlineData(0, 0, "south", "WALL")] // lands on x = 0, still inside
    public void Reason_is_edge_off_the_board_and_wall_inside_it(int x, int y, string direction, string expected)
    {
        var state = atStart with { Position = new Position(x, y) };

        Assert.Equal(expected, VoyageRules.ReasonFor(generated, state, direction));
    }
}
