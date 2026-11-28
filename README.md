# Golden-Fleece-Quest-Services

The C# backend of the Golden Fleece Quest game (a treasure hunt on a grid). Run every test with
`bash scripts/run-tests.sh all`; `bash scripts/run-tests.sh probes` runs only the style-gate proofs.

## Build rules and why

The build itself checks the code style, so a rule cannot be forgotten in a review.

| Rule | How it is enforced | Why |
|---|---|---|
| Nullable warnings are errors | `Directory.Build.props` (`Nullable` enabled, `WarningsAsErrors` includes `nullable`) | A missing value is the most common crash. The compiler must stop it before the program runs. |
| Braces on every `if`/`for`/`while` | `.editorconfig` (`IDE0011` is an error) and `EnforceCodeStyleInBuild` | A one-line `if` without braces hides bugs when someone adds a second line. |
| Naming (PascalCase types and members, camelCase private fields, `I` for interfaces) | `.editorconfig` (`IDE1006` is an error) | Names are how a reader finds their way; one style everywhere. |
| No clock, randomness, file, network or console in `src/Rules` | `RulesGuardTests` scans the rules code for the words `Random`, `DateTime`, `File`, `HttpClient`, `Console`, and the rules project may have no references | Pure rules give the same answer every time, so tests are exact and need no mocks. |
| Probes, run in CI | `tests/Probes/*` are tiny projects with deliberate mistakes (a null assignment, a missing brace). `run-tests.sh probes` requires each to FAIL to build, with the expected error code | Proves the gate really works. A rule that was silently switched off would otherwise look the same as clean code. The probes are NOT in `GoldenFleece.slnx`, so a normal build never compiles them. |
| Locked restore in CI | `Directory.Build.props` sets `RestoreLockedMode` when `CI` is set; each project has a `packages.lock.json` | CI installs exactly the package versions that were reviewed and scanned, and fails if they drift. Versions are pinned once in `Directory.Packages.props`. |
| Exemption list for supplied files | `.editorconfig` lists each unchanged supplied C# file by exact path and switches off only the braces and naming rules for it. `ExemptionListTests` fails on a wildcard or a path that does not exist | The course-supplied code is copied unchanged (not edited), so it cannot be made to comply. Naming each file means a new file is checked by default, and the list shrinks as steps rewrite files. |
| Generated migrations | `.editorconfig` marks `src/GameApi/Migrations/*.cs` as `generated_code = true`, so the braces and naming analyzers skip it. `ExemptionListTests` allows a wildcard ONLY in a generated section with exactly that header, and treats `csharp_prefer_braces = false` or an analyzer severity of none, silent or suggestion as an exemption too | EF Core writes every new migration; it cannot be hand-edited to comply, and a hand edit would be lost on the next generation. Everything else stays checked. |
The game rules stay pure: `src/Rules` has no clock, randomness or I/O (the rule in the "No clock" row above), so every rule can be tested with plain values.
