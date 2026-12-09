# Fallback board

`fallback-7x7.json` is the one known-good board. The game uses it when the random board generator cannot make a
winnable board in `MaximumGenerationAttempts` (100) tries. The service reads and checks it at start-up and stops with
`UNAVAILABLE_FILE` (cannot be read) or `INVALID_FILE` (not a valid board).

The layout was written by hand (S start, E exit, T treasure, # wall; x across, y down):

```
        x=0 x=1 x=2 x=3 x=4 x=5 x=6
y=0      S   .   T1  .   .   .   .
y=1      .   #   .   #   .   .   .
y=2      .   .   #   .   T2  .   .
y=3      .   #   .   #   .   #   .
y=4      .   .   .   .   #   .   T3
y=5      .   #   #   .   .   #   .
y=6      .   .   .   .   .   .   E
```

Budget, worked out on paper (not taken from program output):

- The exit is 6 columns and 6 rows from the start, so no route can be shorter than 6 + 6 = 12 moves.
- A 12-move route that uses only East and South moves and passes the treasures in order exists:
  East, East (T1 at 2,0), East, East, South, South (T2 at 4,2), East, East, South, South (T3 at 6,4), South, South (exit).
  None of those cells is a wall.
- So the shortest route is 12 and the budget is the larger of 12 + `ExtraMovesAllowed` (10) = 22 and `MinimumMoveBudget` (30), so **30**, the `initialMoves` in the file.

The board is stored with the session; it is not regenerated when a saved voyage is loaded. See [backend architecture](../docs/architecture.md) and the [runbook](../docs/runbook.md) for the persistence and verification workflow.
