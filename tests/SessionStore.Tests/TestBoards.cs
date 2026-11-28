namespace Academy.SessionStore.Tests;

/// <summary>
/// Board JSON written by hand for the tests. The reference board is copied from fixtures/board-reference.json
/// (the plan's reference board), never produced by the code under test.
/// </summary>
internal static class TestBoards
{
    /// <summary>The supplied 3 by 3 board: start (0,0), wall (1,1), treasure t1 at (2,0) worth 10, exit (2,2), 6 moves.</summary>
    internal const string referenceJson = """{"id":"reference","name":"Reference treasure hunt","width":3,"height":3,"start":{"x":0,"y":0},"walls":[{"x":1,"y":1}],"treasures":[{"id":"t1","x":2,"y":0,"value":10}],"exit":{"x":2,"y":2},"initialMoves":6}""";

    /// <summary>A different board, so a test cannot pass by returning the reference board for everything.</summary>
    internal const string smallFourByFourJson = """{"id":"test-4x4","name":"Test four by four","width":4,"height":4,"start":{"x":0,"y":0},"walls":[{"x":2,"y":1},{"x":1,"y":3}],"treasures":[{"id":"t1","x":3,"y":0,"value":10}],"exit":{"x":3,"y":3},"initialMoves":9}""";

    internal const string fourByFourStartStateJson = """{"position":{"x":0,"y":0},"movesRemaining":9,"score":0,"collected":[],"status":"playing"}""";
}
