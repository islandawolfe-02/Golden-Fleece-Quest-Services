# Mutation survivors (step 20, ADR 0015)

Executed on the work laptop (WSL, 2026-11-29), Stryker.NET 5.1.0 (version taken from nuget.org metadata with `dotnet tool search dotnet-stryker`
on 2026-11-29: latest 5.1.0). `break` 70, `high` 90, `low` 80 (`stryker-config.json`). Reports: `evidence/mutation/<label>-<time>/<target>/reports/`.
No threshold was lowered and no code was excluded to reach a score. "Timeout" mutants count as detected (a test run that never ends was stopped).

## Scores: first run (RED baseline) and after the new tests (GREEN)

| Target (project mutated, tests that run) | Baseline | Survived at baseline | After | Evidence |
|---|---|---|---|---|
| `rules` (`src/Rules`, Rules.Tests) | 86.89 % | 8 | 100.00 % | `step-20-RED-2-rules.txt`, `step-20-GREEN-1-all.txt` |
| `boards` (`src/Boards`, Boards.Tests) | 62.38 % (below 70: the gate failed with exit 2) | 9 survived, 67 not covered | 98.02 % | `step-20-RED-3-other-targets.txt`, `step-20-GREEN-1-all.txt` |
| `gameapi-boards` (`src/GameApi/Boards`, GameApi.Tests) | 80.88 % | 12 survived, 1 not covered | 98.53 % | `step-20-RED-3-other-targets.txt`, `step-20-GREEN-2-two-targets.txt` |
| `move-safety-shared` (`IdempotencyRules.cs`, `IsSafeId` in `LabHeaders.cs`; SessionStore.Tests) | not measurable at first (see below) | n/a | 100.00 % (97.67 % before the 16 KiB boundary test) | `step-20-GREEN-1-all.txt`, `step-20-GREEN-2-two-targets.txt` |
| `move-safety-api` (`VersionTag.cs`, GameApi.Tests) | 100.00 % | 0 | 100.00 % | `step-20-RED-3-other-targets.txt` |
| `hint` (`HintAdvisor`, `HintReasons`, `HintRequestChecks`; Hint.Tests) | 93.44 % | 4 | 95.08 % | `step-20-RED-3-other-targets.txt`, `step-20-GREEN-1-all.txt` |

The gate can fail: `boards` (98.02 %) run with `--break-at 100` exits non-zero ("The mutation score is lower than the configured break threshold of 100 %"):
`step-20-RED-4b-gate-fails-at-break-100.txt` (the first attempt, `...-RED-4a-...`, was refused because Stryker needs `low` at least as high as `break`; the script now lifts `low` and `high` together with a stricter `--break-at`).

Run time on the Linux-disk copy: about 55 s (rules), 1.5 min (boards), 5 min (gameapi-boards), 2 min (move-safety-shared), 2 min (move-safety-api), 1.5 min (hint); about 12 min for all six, one machine. ADR 0015 says a full run over 10 minutes moves the CI workflow to a nightly schedule, so `mutation.yml` carries a note to do that if the first CI run is over 10 minutes (decide on the first online run).

## Survivors killed by a new test (the survivor was the RED, the test is the GREEN)

| Where | What the mutant changed | New test |
|---|---|---|
| `Rules.cs:15` | the key `"north"` to `""`, and the north step `-1` to `+1` | `RuleBoundaryTests.North_from_the_middle_goes_up_one_row`, `North_into_the_first_row_is_accepted` |
| `Rules.cs:24` | `action is null ||` to `&&` (a non-move type, or a null action, was not rejected) | `A_null_action_is_rejected_as_INVALID_ACTION`, `An_action_type_other_than_move_is_rejected_even_with_a_valid_direction` |
| `Rules.cs:32` | `x < 0` to `x <= 0`, `x >= Width` to `>`, `y >= Height` to `>` | `West_into_the_first_column_is_accepted`, `East_off_the_last_column_...`, `South_off_the_last_row_...` |
| `Rules.cs:33` | `Walls.Any` to `All` (one wall hides the difference) | `A_move_into_any_one_of_several_walls_is_rejected_as_WALL` |
| `Rules.cs:49` | `Treasures.All` to `Any` | `Reaching_the_exit_with_one_treasure_still_missing_is_not_a_win` |
| `BoardChecks.cs` (all 67 uncovered mutants) | the shape checks were only reached through HTTP routes | `BoardChecksTests` (calls `IsWellFormed`, `IsOnGrid`, `StateFitsBoard` directly) |
| `BoardGrid.cs:12`, `:45`, `:46` | the north step; a start outside the grid or on a wall | `BoardGridAndLimitsTests` (distance from the exit needs a step north; a wall or an outside start reaches nothing) |
| `BoardValidator.cs:90`, `RouteCalculator.cs:62` | `> MaxSupportedCount` to `>=` (exactly 3 treasures) | `Three_treasures_are_allowed_...`, `The_route_through_three_treasures_in_a_row_...`, `Four_treasures_are_too_many`, `The_route_with_four_treasures_does_not_exist` |
| `TreasureOrders.cs:25` | the range text in the error message | `Orders_for_a_count_outside_0_to_3_are_refused_and_the_message_names_the_range` |
| `BoardGenerator.cs:58` | `t{i + 1}` to `t{i - 1}` | `BoardFileMessagesAndIdsTests.Generated_treasures_are_named_t1_t2_t3_in_order` |
| `FallbackBoardLoader.cs:23, 38, 53, 56, 60` | each start-up message text, and each `||` of the "missing part" check | `BoardFileMessagesAndIdsTests` (one file per missing part, and the text of each message) |
| `HintRequestChecks.cs:21` | `request is null ||` to `&&` | `HintRequestChecksTests` (null request, no board, no state, negative version, no status) |
| `IdempotencyRules.cs:84` | `<=` to `<` on the 16 KiB limit | `IdempotencyRulesTests.A_stored_answer_may_be_16_KiB_and_no_more` |

## Survivors that remain, each with a reason

| Where | The change | Reason |
|---|---|---|
| `BoardGrid.cs:61` (two mutants) | `current.X + step.X` to `-` (and the same for Y) | **Equivalent.** The four steps are symmetric (north and south, east and west), so subtracting a step visits the same four neighbours. |
| `BoardValidator.cs:65` | the early `return` before `CheckBudget` is removed | **Equivalent.** After the reachability checks, an unreachable treasure or exit makes `ShortestRoute` null, and `CheckBudget` adds nothing for a null route. |
| `RouteCalculator.cs:38` | `length < best` to `<=` | **Equivalent.** Replacing the best length with an equal length changes nothing. |
| `BoardGenerator.cs:35, 81, 83` (Timeout) | `attempt++`, `y++`, `x++` to the decrement | **Detected.** A loop that never ends was stopped by the timeout; Stryker counts a timeout as killed. |
| `RandomSeedSource.cs:7` (not covered) | the body of the production seed source is removed | **By design.** Tests always inject a fixed `ISeedSource` (ADR 0008: randomness is injected so tests are deterministic); asserting real randomness would make a test flaky. The method is one line over `Random.Shared`. |
| `HintRequestChecks.cs:37` (three mutants) | `||` between the width, height, wall and treasure caps to `&&` | **Equivalent in the answer.** The caps run first only to keep the later loops cheap; `BoardValidator` and `BoardChecks` run right after and reject the same boards (`SIZE_TOO_LARGE`, `TOO_MANY_WALLS`, `TOO_MANY_TREASURES`), so a mutated cap changes the cost, not the reply. |

## First run of `move-safety-shared` (a tooling note, not a survivor)

The first attempt could not find the `Shared` project: Stryker only looks at the test project's own project references, and `SessionStore.Tests`
reached `Shared` only through `SessionStore`. `tests/SessionStore.Tests/SessionStore.Tests.csproj` now references `Shared` directly (a test-project change,
no package). A first attempt that listed `GameApi.Tests` as well failed for the same reason, so that target uses `SessionStore.Tests` alone
(`IdempotencyRulesTests` and the `IsSafeId` tests are there). The failed attempts are kept in `step-20-RED-3-other-targets.txt`.

## Mac verification — 2026-12-03

Executed from `1bd34b76a63a45c95772298e44884494ee1b504a` using Stryker.NET 5.1.0 and SDK 10.0.404. All seven targets exited 0 with the existing break threshold 70. No threshold was lowered and no new exclusion was added.

| Target | Score | Killed | Timeout | Survived | Not covered | Compile errors | Ignored | Time |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| `rules` | 100.00% | 61 | 0 | 0 | 0 | 9 | 0 | 19 s |
| `boards` | 98.03% | 199 | 0 | 4 | 0 | 16 | 59 | 28 s |
| `gameapi-boards` | 98.53% | 64 | 3 | 0 | 1 | 35 | 638 | 162 s |
| `move-safety-shared` | 100.00% | 43 | 0 | 0 | 0 | 1 | 153 | 47 s |
| `move-safety-api` | 100.00% | 9 | 0 | 0 | 0 | 25 | 614 | 61 s |
| `voyage-rules` | 100.00% | 22 | 0 | 0 | 0 | 25 | 601 | 69 s |
| `hint` | 95.08% | 58 | 0 | 3 | 0 | 19 | 147 | 29 s |

The four Boards survivors, three Hint survivors and one uncovered `RandomSeedSource` mutant match the cases and written reasons already recorded in this ledger. No new survivor case appeared. Compile errors and ignored mutants are outside the score denominator; timeout mutants count as detected. Counts come from JSON rather than the CLI table.

The Rules target took 19 seconds; the remaining invocation took 396 seconds. Combined execution time was approximately 6 minutes 55 seconds across separate runs. This is Mac timing, not hosted CI timing. Keep the current workflow trigger until the first full CI run establishes whether it exceeds 10 minutes.

Full transcripts, status counts and raw report hashes: `evidence/mac/2026-12-03-mutation-scores.txt`. JSON/HTML reports remain intact in the local `evidence/mutation/mac-rules-20261203T052147Z/` and `evidence/mutation/mac-remaining-20261203T065234Z/` directories; their generated report-folder `.gitignore` files exclude them from normal staging.
