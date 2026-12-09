# Testing and build rules

Run from the repository root. The supported native workflow is the Mac; hosted CI runs the same main gate on Linux. The script exits non-zero for failures. Workflow/source guards may use exit 3 when an input cannot be verified; that is incomplete verification, not a successful check.

## Suite map

| Suite | Local verification, 2026-12-10 | Scope |
|---|---:|---|
| Rules.Tests | 67 | Pure move rules and refusal boundaries. |
| Boards.Tests | 108 | Board shape, reachability, shortest route and move budget. |
| Contract.Tests | 16 | OpenAPI routes/statuses against `docs/api-endpoints.md`. |
| GameApi.Tests | 254 | Routes, move safety, versioning, encryption and telemetry. |
| SessionStore.Tests | 140 | Persistence, migrations, limits and concurrency. |
| Hint.Tests | 95 | Model contract, timeouts, validation and fallback. |
| Node program checks | 87 | Model/listen-host behaviour, Containerfiles, workflows and mutation-runner checks. |
| Python program checks | 16 | Collector/listen-host behaviour and four artifact-policy regression tests. |
| HttpRunner | Passing integration run | A temporary real HTTP stack, including encrypted game calls. |

Historical baseline: [hosted run 47828507604](https://github.com/islandawolfe-02/Golden-Fleece-Quest-Services/actions/runs/47828507604), source `328f1f8`, 2026-12-07. [Current revision verification](../evidence/mac/2026-12-10-backend-docs-and-artifact-tests.txt) records the local outcome without presenting the baseline as a fresh run.

```bash
bash scripts/run-tests.sh all
bash scripts/run-tests.sh probes
bash scripts/run-local.sh
```

`run-local.sh` is an integration harness, not a background development server. It checks its ports, migrates a new temporary database, starts the stack, runs HttpRunner, then stops its own processes and removes that database. It does not use the Minikube PVC.

## Compiler and style gates

| Rule | Enforcement | Reason |
|---|---|---|
| Nullable warnings are errors | `Directory.Build.props` | Reject missing-value mistakes during build. |
| Braces on if/for/while | `.editorconfig`, IDE0011 | Keep edits from changing control flow accidentally. |
| Consistent naming | `.editorconfig`, IDE1006 | Make types and members predictable to find. |
| Pure rules | Rules guard tests and reference restrictions | Keep rules free of I/O, clock and randomness. |
| Deliberately failing probes | `tests/Probes` via `run-tests.sh probes` | Prove that each configured style gate actually fails on the intended diagnostic. |
| Locked restore | `RestoreLockedMode` in CI and committed lockfiles | Resolve the reviewed package graph. |
| Supplied-file exemptions | Exact `.editorconfig` allow-list with tests | Retain the supplied code while checking new files by default. |
| Generated migrations | Narrow generated-code section with exemption tests | Let EF produce migration/snapshot code without broad analyzer exemptions. |
| Schema/model agreement | Snapshot, migration and old-schema tests | Catch model drift and check the intended compatibility case. |

The probe projects are deliberately outside `GoldenFleece.slnx`. A normal solution build must not compile them as production projects.

## Mutation testing

```bash
dotnet tool restore
bash scripts/run-mutation.sh all
bash scripts/run-mutation.sh rules
```

The pinned Stryker.NET tool runs seven scoped pure-logic targets from a temporary copy and keeps the generated reports under `evidence/mutation/`. The break threshold remains 70%; HTTP routes, EF mappings and resilience pipelines are not mutation-score claims. [The mutation ledger](../evidence/mutation-survivors.md) records scores and residual cases. Full HTML/JSON output is generated evidence, not test source.

On macOS, the runner uses `timeout` or Homebrew's `gtimeout`. When needed, install `coreutils`. Source files and fixtures under `tests/` are tracked; `bin`, `obj`, caches and generated mutation reports remain excluded.

## Artifact-policy regression tests

`tests/Programs/test_artifact_policy.py` promotes the previous local verification helper into unittest discovery. It checks actual workflow behaviour/configuration:

- The CI logging pipeline preserves exits 0, 1 and 3 while capturing this run's output.
- Regular CI uploads only its new failure log and keeps it for one day.
- Mutation uploads include the current run/attempt rather than earlier reports.
- Build records expire after one day while CI publication dependencies and both image platforms remain required.

```bash
python3 -m unittest discover -s tests/Programs -p test_artifact_policy.py -v
```

The ported tests were also exercised against copies with missing pipefail, seven-day retention, a broad historical-report path and a single-platform build. Each altered configuration was rejected.

## Contract documentation

The endpoint document is executable input to `Contract.Tests`. Keep its section labels and table column order. The parser recognizes the second column's `METHOD /path` shape; unrelated tables must not imitate it. A prose refresh must not silently add/remove routes or statuses.

## Scan scope

`bash scripts/check-vulnerabilities.sh` checks application NuGet findings at High/Critical severity. The model has no npm package dependency graph. Local dotnet-ef/Stryker inventories were scanned separately in the [2026-12-03 tool evidence](../evidence/mac/2026-12-03-local-tool-scans.txt); solution-level scans do not establish tool coverage. Native framework binaries and bundled runtime packages need image/inventory checks as well.

Recorded image results apply to the exact build and scanner database. Runtime package removal is not an exemption: rebuild, re-scan and repeat the relevant smoke controls for a new image.

The native smoke script verifies that model's unused npm and Collector's pip/ensurepip copies are absent. Interpreter minor-version updates must keep the cleanup paths and these controls aligned. Main publication's platform-index check proves architecture availability; GitOps separately scans the selected published digests on both architectures before adoption.

## Reading CI failures

Start with the first failed job rather than the workflow's overall red status. A failed `build-test` job prevents the dependent image smoke and publication jobs from running; it is not evidence of a Trivy failure. Dependabot's update workflow and its proposal's application CI are also separate runs.

The initial main run at `1fa4a16` failed `Collector_url_receives_the_action_span_with_the_request_id`: the move returned HTTP 503 instead of 200. [Attempt 2](https://github.com/islandawolfe-02/Golden-Fleece-Quest-Services/actions/runs/48408289042/attempts/2) passed the test gate, image smoke/scan and publication. The cause of the initial failure has not been confirmed. The retry is recorded as recovery of that run, not as a fix to the test or a proof that telemetry cannot fail.
