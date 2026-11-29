using Academy.Rules;
using Academy.Shared;
using Xunit;

namespace Academy.Boards.Tests;

/// <summary>
/// Step 20 (mutation testing): the shape checks that guard the session-store and the hint service were only tested through their
/// HTTP routes, so no test in this project reached them. These tests call them directly, on the reference board (3 by 3, wall (1,1),
/// treasure t1 at (2,0), exit (2,2), 6 moves), with every expected answer written out by hand.
/// </summary>
public class BoardChecksTests
{
    private static GameState StateAt(int x, int y, int movesRemaining = 6, int score = 0, IReadOnlyList<string>? collected = null)
    {
        return new GameState(new Position(x, y), movesRemaining, score, collected ?? [], "playing");
    }

    [Fact]
    public void The_reference_board_is_well_formed()
    {
        Assert.True(BoardChecks.IsWellFormed(ReferenceBoard.Value));
    }

    [Fact]
    public void No_board_at_all_is_not_well_formed()
    {
        Assert.False(BoardChecks.IsWellFormed(null));
    }

    public static TheoryData<string> MissingParts() => new()
    {
        "Id", "Name", "Start", "Exit", "Walls", "Treasures",
    };

    [Theory]
    [MemberData(nameof(MissingParts))]
    public void A_board_with_a_missing_part_is_not_well_formed(string part)
    {
        // Arrange: the JSON reader does not enforce non-null fields, so a part can be null at run time.
        var reference = ReferenceBoard.Value;
        var broken = part switch
        {
            "Id" => reference with { Id = null! },
            "Name" => reference with { Name = null! },
            "Start" => reference with { Start = null! },
            "Exit" => reference with { Exit = null! },
            "Walls" => reference with { Walls = null! },
            _ => reference with { Treasures = null! },
        };

        // Act and Assert
        Assert.False(BoardChecks.IsWellFormed(broken));
    }

    [Fact]
    public void A_board_with_a_zero_width_is_not_well_formed()
    {
        Assert.False(BoardChecks.IsWellFormed(ReferenceBoard.Value with { Width = 0 }));
    }

    [Fact]
    public void A_board_with_a_zero_height_is_not_well_formed()
    {
        Assert.False(BoardChecks.IsWellFormed(ReferenceBoard.Value with { Height = 0 }));
    }

    [Fact]
    public void A_board_with_no_moves_is_not_well_formed()
    {
        Assert.False(BoardChecks.IsWellFormed(ReferenceBoard.Value with { InitialMoves = 0 }));
    }

    [Fact]
    public void A_board_one_cell_wide_and_high_with_one_move_is_well_formed()
    {
        // The smallest positive sizes are allowed (the check is "greater than zero").
        Assert.True(BoardChecks.IsWellFormed(ReferenceBoard.Value with { Width = 1, Height = 1, InitialMoves = 1 }));
    }

    [Fact]
    public void A_null_wall_in_the_list_is_not_well_formed()
    {
        Assert.False(BoardChecks.IsWellFormed(ReferenceBoard.Value with { Walls = [null!] }));
    }

    [Fact]
    public void A_null_treasure_in_the_list_is_not_well_formed()
    {
        Assert.False(BoardChecks.IsWellFormed(ReferenceBoard.Value with { Treasures = [null!] }));
    }

    [Fact]
    public void A_treasure_without_an_id_is_not_well_formed()
    {
        Assert.False(BoardChecks.IsWellFormed(ReferenceBoard.Value with { Treasures = [new Treasure(null!, 2, 0, 10)] }));
    }

    [Theory]
    [InlineData(0, 0, true)]
    [InlineData(2, 2, true)]
    [InlineData(-1, 0, false)]
    [InlineData(0, -1, false)]
    [InlineData(3, 0, false)]
    [InlineData(0, 3, false)]
    public void A_cell_is_on_the_grid_only_inside_the_width_and_height(int x, int y, bool expected)
    {
        Assert.Equal(expected, BoardChecks.IsOnGrid(ReferenceBoard.Value, new Position(x, y)));
    }

    [Fact]
    public void A_start_state_fits_the_reference_board()
    {
        Assert.True(BoardChecks.StateFitsBoard(ReferenceBoard.Value, StateAt(0, 0)));
    }

    [Fact]
    public void A_state_without_a_position_does_not_fit()
    {
        Assert.False(BoardChecks.StateFitsBoard(ReferenceBoard.Value, StateAt(0, 0) with { Position = null! }));
    }

    [Fact]
    public void A_state_without_a_collected_list_does_not_fit()
    {
        Assert.False(BoardChecks.StateFitsBoard(ReferenceBoard.Value, StateAt(0, 0) with { Collected = null! }));
    }

    [Fact]
    public void A_state_that_collected_a_treasure_of_the_board_fits()
    {
        Assert.True(BoardChecks.StateFitsBoard(ReferenceBoard.Value, StateAt(2, 0, movesRemaining: 4, score: 10, collected: ["t1"])));
    }

    [Fact]
    public void A_state_that_collected_a_treasure_the_board_does_not_have_does_not_fit()
    {
        Assert.False(BoardChecks.StateFitsBoard(ReferenceBoard.Value, StateAt(0, 0, collected: ["t9"])));
    }

    [Theory]
    [InlineData(3, 0)]
    [InlineData(0, 3)]
    [InlineData(-1, 0)]
    [InlineData(0, -1)]
    public void A_state_off_the_grid_does_not_fit(int x, int y)
    {
        Assert.False(BoardChecks.StateFitsBoard(ReferenceBoard.Value, StateAt(x, y)));
    }

    [Fact]
    public void A_state_standing_on_a_wall_does_not_fit()
    {
        Assert.False(BoardChecks.StateFitsBoard(ReferenceBoard.Value, StateAt(1, 1)));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(6, true)]
    [InlineData(-1, false)]
    [InlineData(7, false)]
    public void The_moves_left_must_be_between_zero_and_the_budget(int movesRemaining, bool expected)
    {
        Assert.Equal(expected, BoardChecks.StateFitsBoard(ReferenceBoard.Value, StateAt(0, 0, movesRemaining)));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(10, true)]
    [InlineData(-1, false)]
    public void The_score_must_not_be_negative(int score, bool expected)
    {
        Assert.Equal(expected, BoardChecks.StateFitsBoard(ReferenceBoard.Value, StateAt(0, 0, score: score)));
    }
}
