using System.Text.Json;
using Academy.Rules;
using Academy.Shared;
using Xunit;
using static Academy.Hint.Tests.ReferenceCase;

namespace Academy.Hint.Tests;

/// <summary>
/// Step 11: the hint logic with no network. The model is a <see cref="FixedHintModel"/>. Expected values are worked out
/// by hand on the reference board: from the start (0,0) north and west leave the board, so east and south are permitted.
/// </summary>
public class HintAdvisorTests
{
    private const string goodExplanation = "East moves you towards the treasure.";

    private static HintAdvisor AdvisorWith(FixedHintModel model)
    {
        return new HintAdvisor(model);
    }

    private static FixedHintModel Answering(string? direction, string? explanation)
    {
        return new FixedHintModel(new ModelReply(ModelOutcome.Answered, direction, explanation));
    }

    [Fact]
    public async Task Valid_model_answer_is_returned_with_source_model()
    {
        // Arrange: the model suggests south, which is permitted from the start.
        var model = Answering("south", goodExplanation);

        // Act
        var reply = await AdvisorWith(model).AdviseAsync(Reference, PlayingAt(0, 0), 0, RequestId);

        // Assert
        Assert.Equal("south", reply.Hint!.Action.Direction);
        Assert.Equal("move", reply.Hint.Action.Type);
        Assert.Equal(goodExplanation, reply.Hint.Explanation);
        Assert.Equal("model", reply.Source);
        Assert.Null(reply.FallbackReason);
        Assert.Equal(RequestId, reply.RequestId);
    }

    [Fact]
    public async Task Direction_up_gives_fallback_with_reason_validation()
    {
        // Arrange: "up" is not a direction of this game (the supplied validation mode).
        var model = Answering("up", "Simulated invalid answer.");

        // Act
        var reply = await AdvisorWith(model).AdviseAsync(Reference, PlayingAt(0, 0), 0, RequestId);

        // Assert: the first permitted direction from the start is east.
        Assert.Equal("east", reply.Hint!.Action.Direction);
        Assert.Equal("Fallback (simulated model answer failed validation): east is the first permitted direction in N, E, S, W order.", reply.Hint.Explanation);
        Assert.Equal("fallback", reply.Source);
        Assert.Equal("validation", reply.FallbackReason);
    }

    [Fact]
    public async Task A_direction_the_rules_refuse_gives_fallback_with_reason_validation()
    {
        // Arrange: from (1,0) south is the wall at (1,1). The name is right, but the rules say no.
        var model = Answering("south", goodExplanation);

        // Act
        var reply = await AdvisorWith(model).AdviseAsync(Reference, PlayingAt(1, 0), 0, RequestId);

        // Assert: from (1,0) the permitted directions are east and west, so the fallback is east.
        Assert.Equal("east", reply.Hint!.Action.Direction);
        Assert.Equal("validation", reply.FallbackReason);
    }

    [Fact]
    public async Task Model_timeout_gives_fallback_with_reason_timeout()
    {
        // Arrange
        var model = new FixedHintModel(new ModelReply(ModelOutcome.TimedOut));

        // Act
        var reply = await AdvisorWith(model).AdviseAsync(Reference, PlayingAt(0, 0), 0, RequestId);

        // Assert
        Assert.Equal("Fallback (simulated model timed out): east is the first permitted direction in N, E, S, W order.", reply.Hint!.Explanation);
        Assert.Equal("fallback", reply.Source);
        Assert.Equal("timeout", reply.FallbackReason);
    }

    [Fact]
    public async Task Unreachable_model_gives_fallback_with_reason_unavailable()
    {
        // Arrange
        var model = new FixedHintModel(new ModelReply(ModelOutcome.Unavailable));

        // Act
        var reply = await AdvisorWith(model).AdviseAsync(Reference, PlayingAt(0, 0), 0, RequestId);

        // Assert
        Assert.Equal("Fallback (simulated model unavailable): east is the first permitted direction in N, E, S, W order.", reply.Hint!.Explanation);
        Assert.Equal("unavailable", reply.FallbackReason);
    }

    [Fact]
    public async Task No_permitted_direction_gives_null_hint_and_the_model_is_not_called()
    {
        // Arrange: a won game accepts no move.
        var model = Answering("east", goodExplanation);

        // Act
        var reply = await AdvisorWith(model).AdviseAsync(Reference, Won(), 4, RequestId);

        // Assert
        Assert.Null(reply.Hint);
        Assert.Equal("fallback", reply.Source);
        Assert.Null(reply.FallbackReason);
        Assert.Equal(0, model.Calls);
    }

    [Fact]
    public async Task A_playing_state_boxed_in_by_walls_gives_null_hint_and_the_model_is_not_called()
    {
        // Arrange: a 2 by 2 board with walls at (1,0) and (0,1): from the start (0,0) every way is wall or edge.
        var boxedIn = new Board("boxed", "Boxed in", 2, 2, new Position(0, 0), [new Position(1, 0), new Position(0, 1)], [], new Position(1, 1), 4);
        var model = Answering("east", goodExplanation);

        // Act
        var reply = await AdvisorWith(model).AdviseAsync(boxedIn, PlayingAt(0, 0), 0, RequestId);

        // Assert
        Assert.Null(reply.Hint);
        Assert.Equal(0, model.Calls);
    }

    [Fact]
    public async Task Explanation_over_160_characters_fails_validation()
    {
        // Arrange: 161 characters, one more than the limit.
        var model = Answering("east", new string('x', 161));

        // Act
        var reply = await AdvisorWith(model).AdviseAsync(Reference, PlayingAt(0, 0), 0, RequestId);

        // Assert
        Assert.Equal("fallback", reply.Source);
        Assert.Equal("validation", reply.FallbackReason);
    }

    [Fact]
    public async Task Explanation_of_exactly_160_characters_is_accepted()
    {
        // Arrange
        var explanation = new string('x', 160);
        var model = Answering("east", explanation);

        // Act
        var reply = await AdvisorWith(model).AdviseAsync(Reference, PlayingAt(0, 0), 0, RequestId);

        // Assert
        Assert.Equal("model", reply.Source);
        Assert.Equal(explanation, reply.Hint!.Explanation);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Missing_or_blank_explanation_fails_validation(string? explanation)
    {
        // Arrange
        var model = Answering("east", explanation);

        // Act
        var reply = await AdvisorWith(model).AdviseAsync(Reference, PlayingAt(0, 0), 0, RequestId);

        // Assert
        Assert.Equal("validation", reply.FallbackReason);
    }

    [Fact]
    public async Task Missing_direction_fails_validation()
    {
        // Arrange
        var model = Answering(null, goodExplanation);

        // Act
        var reply = await AdvisorWith(model).AdviseAsync(Reference, PlayingAt(0, 0), 0, RequestId);

        // Assert
        Assert.Equal("validation", reply.FallbackReason);
    }

    [Theory]
    [InlineData(0, 1, "north")]
    [InlineData(0, 0, "east")]
    [InlineData(2, 0, "south")]
    [InlineData(1, 2, "east")]
    public async Task Fallback_is_the_first_permitted_direction_in_N_E_S_W_order(int x, int y, string expected)
    {
        // Arrange: by hand on the reference board, the permitted directions are
        //   (0,1): north, south;  (0,0): east, south;  (2,0): south, west;  (1,2): east, west.
        var model = new FixedHintModel(new ModelReply(ModelOutcome.TimedOut));

        // Act
        var reply = await AdvisorWith(model).AdviseAsync(Reference, PlayingAt(x, y), 0, RequestId);

        // Assert
        Assert.Equal(expected, reply.Hint!.Action.Direction);
    }

    [Fact]
    public void Permitted_directions_query_equals_its_loop_twin()
    {
        // Arrange: every cell of the board, playing and finished.
        var states = new List<GameState>();
        for (var y = 0; y < Reference.Height; y++)
        {
            for (var x = 0; x < Reference.Width; x++)
            {
                states.Add(PlayingAt(x, y));
            }
        }

        states.Add(Won());

        foreach (var state in states)
        {
            // Act
            var byQuery = HintAdvisor.PermittedDirections(Reference, state);
            var byLoop = PermittedByLoop(Reference, state);

            // Assert
            Assert.Equal(byLoop, byQuery);
        }
    }

    // The same answer as the LINQ query, written as a plain loop, so the query is checked against something simpler.
    private static List<string> PermittedByLoop(Board board, GameState state)
    {
        var order = new[] { "north", "east", "south", "west" };
        var permitted = new List<string>();
        foreach (var direction in order)
        {
            var result = Academy.Rules.Rules.EvaluateMove(board, state, new MoveAction("move", direction));
            if (result.Accepted)
            {
                permitted.Add(direction);
            }
        }

        return permitted;
    }

    [Fact]
    public async Task Advice_never_changes_the_state_it_was_given()
    {
        // Arrange: a state with a collected treasure, so a changed list would show.
        var state = new GameState(new Position(2, 0), 4, 10, ["t1"], "playing");
        var boardBefore = JsonSerializer.Serialize(Reference, JsonOptions.Web);
        var stateBefore = JsonSerializer.Serialize(state, JsonOptions.Web);
        var advisor = AdvisorWith(Answering("south", goodExplanation));

        // Act: twice, the second time to see that the first call left nothing behind.
        var first = await advisor.AdviseAsync(Reference, state, 2, RequestId);
        var second = await advisor.AdviseAsync(Reference, state, 2, RequestId);

        // Assert: the same advice both times, and the inputs are exactly as they were.
        Assert.Equal(first, second);
        Assert.Equal(stateBefore, JsonSerializer.Serialize(state, JsonOptions.Web));
        Assert.Equal(boardBefore, JsonSerializer.Serialize(Reference, JsonOptions.Web));
    }

    [Fact]
    public void Reasons_are_named_constants()
    {
        Assert.Equal("model", HintReasons.SourceModel);
        Assert.Equal("fallback", HintReasons.SourceFallback);
        Assert.Equal("validation", HintReasons.Validation);
        Assert.Equal("timeout", HintReasons.Timeout);
        Assert.Equal("unavailable", HintReasons.Unavailable);
        Assert.Equal(160, HintAdvisor.MaximumExplanationLength);
    }
}
