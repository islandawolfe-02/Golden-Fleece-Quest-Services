using Academy.Rules;
using Academy.Shared;
using Xunit;

namespace Academy.Hint.Tests;

/// <summary>
/// Step 20 (mutation testing): the guard clauses of <see cref="HintRequestChecks"/> called directly. The route tests reach them through
/// JSON, where a null request is turned away earlier, so these cases (a missing part, a negative version) were not proved on their own.
/// </summary>
public class HintRequestChecksTests
{
    private static GameState StartState()
    {
        return new GameState(new Position(0, 0), 6, 0, [], "playing");
    }

    [Fact]
    public void The_reference_board_at_its_start_is_a_valid_request()
    {
        Assert.True(HintRequestChecks.IsValid(new HintRequest(ReferenceBoard.Value, StartState(), 0)));
    }

    [Fact]
    public void No_request_is_not_valid()
    {
        Assert.False(HintRequestChecks.IsValid(null));
    }

    [Fact]
    public void A_request_without_a_board_is_not_valid()
    {
        Assert.False(HintRequestChecks.IsValid(new HintRequest(null!, StartState(), 0)));
    }

    [Fact]
    public void A_request_without_a_state_is_not_valid()
    {
        Assert.False(HintRequestChecks.IsValid(new HintRequest(ReferenceBoard.Value, null!, 0)));
    }

    [Fact]
    public void A_negative_state_version_is_not_valid_and_zero_is()
    {
        Assert.False(HintRequestChecks.IsValid(new HintRequest(ReferenceBoard.Value, StartState(), -1)));
        Assert.True(HintRequestChecks.IsValid(new HintRequest(ReferenceBoard.Value, StartState(), 0)));
    }

    [Fact]
    public void A_state_without_a_status_is_not_valid()
    {
        Assert.False(HintRequestChecks.IsValid(new HintRequest(ReferenceBoard.Value, StartState() with { Status = null! }, 0)));
    }
}
