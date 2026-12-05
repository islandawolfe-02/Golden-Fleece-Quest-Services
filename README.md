# Golden-Fleece-Quest-Services

The C# backend of the Golden Fleece Quest game (a treasure hunt on a grid). Run every test with
`bash scripts/run-tests.sh all`; `bash scripts/run-tests.sh probes` runs only the style-gate proofs. `bash scripts/run-tests-linux-disk.sh all` does the same on a temporary copy on the WSL disk (about twice as fast; it prints the tested commit and always deletes the copy; `--selftest` checks that). The real gate is still `run-tests.sh all` in the repo.

Mac verification on 2026-12-03: the full gate passed 680 .NET tests, 87 Node tests, 12 Python tests, the style probes and local HTTP integration. See `evidence/mac/2026-12-03-full-backend-gate.txt`. The 2026-12-03 application NuGet/npm audits passed (see `evidence/mac/2026-12-03-application-audits.txt`). Runtime verification on 2026-12-05 passed the arm64 container integration smoke and seven HIGH/CRITICAL image scans: all five arm64 images plus model and collector on amd64. See `evidence/mac/2026-12-05-runtime-images.txt`; the earlier blocked scans remain in `evidence/mac/2026-12-03-image-scans.txt`. Hosted workflow and actual deployment verification remain pending.

## Build rules and why

The build itself checks the code style, so a rule cannot be forgotten in a review.

| Rule | How it is enforced | Why |
|---|---|---|
| Nullable warnings are errors | `Directory.Build.props` (`Nullable` enabled, `WarningsAsErrors` includes `nullable`) | A missing value is the most common crash. The compiler must stop it before the program runs. |
| Braces on every `if`/`for`/`while` | `.editorconfig` (`IDE0011` is an error) and `EnforceCodeStyleInBuild` | A one-line `if` without braces hides bugs when someone adds a second line. |
| Naming (PascalCase types and members, camelCase private fields, `I` for interfaces) | `.editorconfig` (`IDE1006` is an error) | Names are how a reader finds their way; one style everywhere. |
| No clock, randomness, file, network or console in `src/Rules` | `RulesGuardTests` scans the rules code for the words `Random`, `DateTime`, `File`, `HttpClient`, `Console`, and the rules project may have no references | Pure rules give the same answer every time, so tests are exact and need no mocks. |
| Probes, run in CI | `tests/Probes/*` are tiny projects with deliberate mistakes (a null assignment, a missing brace, a lower-case method name). `run-tests.sh probes` requires each to FAIL to build, with the expected error code | Proves the gate really works. A rule that was silently switched off would otherwise look the same as clean code. The probes are NOT in `GoldenFleece.slnx`, so a normal build never compiles them. |
| Locked restore in CI | `Directory.Build.props` sets `RestoreLockedMode` when `CI` is set; each project has a `packages.lock.json` | CI installs exactly the package versions that were reviewed and scanned, and fails if they drift. Versions are pinned once in `Directory.Packages.props`. |
| Exemption list for supplied files | `.editorconfig` lists each unchanged supplied C# file by exact path and switches off only the braces and naming rules for it. `ExemptionListTests` is an allowlist: any section header or key = value line it does not name fails, and a named path that does not exist fails | The course-supplied code is copied unchanged (not edited), so it cannot be made to comply. Naming each file means a new file is checked by default, and the list shrinks as steps rewrite files. |
| Generated migrations | `.editorconfig` marks `src/SessionStore/Migrations/*.cs` as `generated_code = true`, so the braces and naming analyzers skip it. `ExemptionListTests` allows that one header and only the key `generated_code = true` in it | EF Core writes every new migration; it cannot be hand-edited to comply, and a hand edit would be lost on the next generation. Everything else stays checked. |
| New migrations | `dotnet tool restore`, then `dotnet ef migrations add <Name> --project src/SessionStore --startup-project src/SessionStore --namespace Academy.Api.Migrations`. The tool is pinned in `.config/dotnet-tools.json` (10.0.12). Run it on a throwaway database only. M1 is never edited (`Supplied_migration_files_are_unchanged`); every change after it only adds nullable or defaulted columns or new tables, so the previous image still works (`Old_schema_model_can_read_and_write_new_database`). | A hand-written migration or snapshot is easy to get wrong; `Model_matches_snapshot` fails when the model changes without a migration. The one-line comment above the namespace in M2 ("Why Academy.Api.Migrations (not Academy.SessionStore): it matches the supplied M1; EF finds migrations by assembly") was written by hand, so regenerating a migration loses it; put it back.  |

The board validator lives in the pure `src/Boards` library, shared by `game-api` and `session-store`: defence in depth, because the store does not trust its caller (any process can reach it until the NetworkPolicy exists), so it refuses an unwinnable or overlapping board itself instead of relying on `game-api` to have checked. One shared copy cannot drift apart.

The game rules stay pure: `src/Rules` has no clock, randomness or I/O (the rule in the "No clock" row above), so every rule can be tested with plain values.

## Settings (environment variables)

| Name | Service | Meaning | Default |
|---|---|---|---|
| `RELEASE_LABEL` | `game-api`, `session-store` | The release the image reports in the `X-Lab-Release` response header and in the start-up log line. Leading and trailing spaces are removed. | `unknown`. An empty or blank value also gives `unknown` (Kubernetes writes `value: ""` for an unset label), so a build with no label never claims to be a known-good release. |
| `SESSION_STORE_URL` | `game-api` | The address of the session-store service, for example `http://127.0.0.1:5057`. Every create, load and save goes there. | None. `game-api` refuses to start when it is missing, empty, or not an `http`/`https` URL, and the error names the setting. |

## Containers (step 18)

Five Containerfiles, built with the repo root as the context: `src/GameApi`, `src/SessionStore`, `src/Hint`, `model` and `collector`. Each runs as a numeric non-root user, has a `HEALTHCHECK` on the plan's path, and starts from a base image pinned by digest. The four base-image indexes are verified for `linux/amd64` and `linux/arm64`. The Mac arm64 container smoke test passed on 2026-12-05 with model and collector under the GitOps pod user/filesystem restrictions, including service DNS, collector span writes and forwarding to a local Loki protocol control. All five arm64 images and the rebuilt model/collector amd64 images passed the HIGH/CRITICAL vulnerability and secret scans with OS package inventories present. The model image omits unused npm; the standard-library collector omits pip and its bootstrap copy and uses the pinned OS fixes. Full amd64 service integration, hosted publication, published-image platform checks and real cluster/Loki verification remain pending. `scripts/check-containerfiles.sh` reads the files (it never builds anything) and exits 0 when every rule holds, 1 when one is broken, and 3 (PENDING, not a pass) while a placeholder is left. `scripts/smoke-containers.sh` builds and runs the images; it refuses to run unless `GFQ_SMOKE_ALLOWED=yes` is set, because it is only for CI or the Mac, never the work laptop. The address `0.0.0.0` appears only inside these Containerfiles.

## Release approval (step 20a)

Moving the `release` tag of the images (the release-tag job in `publish.yml`) and a rollback (`rollback.yml`) both run in a GitHub environment called `release`, so GitHub waits for a reviewer before either job starts. The owner creates the `release` environment on GitHub during the Mac setup, with himself as the required reviewer. **Until that setting exists, these two jobs are PENDING that setting** (nothing here creates it or calls GitHub). The two jobs also share one queue (`release-tag`), and `publish.yml` refuses to push a `vX.Y.Z` tag that already exists for an image.

GitHub creates a missing environment with no reviewers, so both jobs also start with a step that fails unless the repository variable `RELEASE_ENVIRONMENT_READY` is `true`. Mac setup, in this order: (1) create the `release` environment with the owner as required reviewer; (2) only then set the repository variable `RELEASE_ENVIRONMENT_READY` to `true`.

## Mutation testing (step 20)

`dotnet tool restore` installs the pinned local tool Stryker.NET (5.1.0, `.config/dotnet-tools.json`). `bash scripts/run-mutation.sh all` uses a temporary copy under the local home directory (macOS/Linux, or the WSL Linux disk) and, for each pure-logic target (the rules, the board code, the board generator and loader, the move-safety checks, the hint advisor), breaks the code on purpose and re-runs the tests. A change no test notices is a survivor. The score must stay at or above 70 (`stryker-config.json`); the first scores, the tests added for each survivor and the survivors that remain (with a written reason) are in `evidence/mutation-survivors.md`. The tool is for development and CI and is excluded from application projects and published images. The separate NuGet scans of Stryker 5.1.0 and dotnet-ef 10.0.12 on 2026-12-03 found no HIGH/CRITICAL advisories, with complete expected package inventories (see `evidence/mac/2026-12-03-local-tool-scans.txt`). Mac mutation verification passed all seven targets (see `evidence/mutation-survivors.md`); hosted mutation timing and framework/native-binary audits remain pending.

## Move budget on generated boards (step 22)

A new 7x7 board gets the larger of two numbers: the shortest winning route plus 10 spare moves (`ExtraMovesAllowed`), and 30
(`MinimumMoveBudget`). Why: on a board where the best route is short, 10 spare moves leave too little room to explore, so 30 is
the floor (owner decision, 2026-11-30). The 3x3 `reference` board keeps its supplied budget of 6. A session that already exists
keeps the budget stored with it; only new boards change. The fallback board's budget is 30 (shortest 12 plus 10 is 22, below the floor).

## Crash rule on generated boards (step 21)

On a generated `random-7x7` board a move into a rock or off the edge ends the voyage: the answer is 200, the status becomes `lost`, and position, score and moves stay as they were (the voyage ran into trouble, it did not run out of moves). The supplied rules still refuse such a move; `VoyageRules` (game-api, pure, owned) turns that refusal into the wreck, so `src/Rules` is untouched. The `reference` board keeps the supplied rule (409 `ILLEGAL_ACTION`, state unchanged) on purpose: criterion 2 needs a rejected wall move with unchanged storage, and the supplied checks rely on it. A wreck is told from running out of moves by `movesRemaining` (above 0 for a wreck), so no new stored field or migration was needed. The wreck rule is a mutation-test target (`voyage-rules`).

## Logging and tracing a request id

Every service writes one JSON object per line. A line written while a request runs carries two log scopes: our own `RequestId` (the client's `X-Request-Id`, or the one the service made) and the framework's own `RequestId` scope (a different value, such as `0HN...`), plus `TraceId` and `SpanId`. Because the framework scope has the same name, **search by a line filter on the client's id** (the Grafana dashboards search for the `requestId` text in the line, for example `{app="game-api"} |= "req-123"`), not by a label named `RequestId`. The id the client sent is the one to trace; the framework's value only identifies the server connection.

## Owned changes to the supplied programs that are not C#

| Change | Where | Why | Tests |
|---|---|---|---|
| O19: the optional `LISTEN_HOST` setting (default `127.0.0.1`; an IPv4 address only; anything else exits with code 2) | `model/listen-host.mjs` (new), `model/server.mjs`, `collector/collector.py` (each change is wrapped in `P5 owned: O19` markers), and `model/Containerfile` (copies the new file) | A pod that listens on `127.0.0.1` cannot be reached by its Service, so only the pod's environment on the Mac's cluster sets `LISTEN_HOST=0.0.0.0`. On a laptop nothing sets it, so every process stays on `127.0.0.1`. | `tests/Programs/listen-host.test.mjs` (`node --test`) and `tests/Programs/test_listen_host.py` (`unittest`), run by `scripts/run-tests.sh all`. They never start a server on `0.0.0.0`. |
| O13: in `HINT_MODE=validation` the model passes its impossible answer (`up`) on as a model answer instead of falling back itself | `model/server.mjs` (`advise`, wrapped in `P5 owned: O13` markers) | The C# `hint` service is the validator now: it must see the bad answer to reject it and fall back with reason `validation`. If the model fixed the answer first, the validation fallback could never be shown. The `success` and `timeout` modes are unchanged. | `tests/Programs/model-modes.test.mjs` (`node --test`): the validation test failed first (step 17 RED), the success and timeout tests are guards. |

## Evidence

The raw outputs of the red and green test runs of every step are in `evidence/`, named `step-NN-...`; a re-run gets a new file name and no file is overwritten. The first line of a file from step 20b is the commit the run was made on.

Evidence redacted 2026-11-29: local user names and the local folder path replaced with placeholders; nothing else changed.
