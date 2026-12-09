<h1 align="center">Golden Fleece Quest · Services</h1>

<p align="center">
  <strong>The server decides. One service owns the data.</strong><br>
  Pure C# rules · Encrypted game requests · Safe move replay · Observable failure handling
</p>

<p align="center">
  <img src="https://raw.githubusercontent.com/islandawolfe-02/Golden-Fleece-Quest/main/assets/quest-banner.svg" alt="Golden Fleece Quest: the Argo sailing a navy sea" width="1200">
</p>

<p align="center">
  <a href="https://github.com/islandawolfe-02/Golden-Fleece-Quest-Services/actions/workflows/publish.yml"><img src="https://img.shields.io/github/actions/workflow/status/islandawolfe-02/Golden-Fleece-Quest-Services/publish.yml?branch=main&amp;event=push&amp;label=Backend%20CI&amp;logo=githubactions&amp;logoColor=white&amp;labelColor=0B1B33" alt="Backend main CI status"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-Apache--2.0-E6B530?labelColor=0B1B33" alt="License: Apache-2.0"></a>
  <a href="global.json"><img src="https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet&amp;logoColor=white&amp;labelColor=0B1B33" alt=".NET 10"></a>
  <a href="docs/architecture.md#persistence"><img src="https://img.shields.io/badge/Storage-SQLite-003B57?logo=sqlite&amp;logoColor=white&amp;labelColor=0B1B33" alt="Storage: SQLite"></a>
  <a href=".github/dependabot.yml"><img src="https://img.shields.io/badge/Dependabot-weekly-025E8C?logo=dependabot&amp;logoColor=white&amp;labelColor=0B1B33" alt="Dependabot configured weekly"></a>
</p>

<p align="center">
  <a href="#what-runs-here">Services</a> ·
  <a href="#request-flow">Request flow</a> ·
  <a href="#build-and-test">Build and test</a> ·
  <a href="#ci-publish-and-rollback">Delivery</a> ·
  <a href="#technical-blockers-resolved">Progress</a> ·
  <a href="#documentation">Documentation</a>
</p>

---

This is the backend of [Golden Fleece Quest](https://github.com/islandawolfe-02/Golden-Fleece-Quest), an academy capstone built around a sea-chart puzzle. Three .NET services run the game, a Node.js program simulates the external hint provider, and a Python collector forwards action spans. The [frontend](https://github.com/islandawolfe-02/Golden-Fleece-Quest-Web) owns the browser and Harbour edge; [GitOps](https://github.com/islandawolfe-02/Golden-Fleece-GitOps) owns the Minikube deployment.

| Game logic | Stored state | Advice | Verification |
|:---:|:---:|:---:|:---:|
| **Pure rules**, server-authoritative | **One SQLite owner**, versioned writes | **Validated model output**, deterministic fallback | **680 .NET tests**, plus program and integration checks |

## What runs here

| Component | Responsibility | Local integration port | Container port |
|---|---|---:|---:|
| **game-api** | Browser-facing API, encrypted channel, board generation, rules, move safety and action telemetry | 5055 | 8080 |
| **session-store** | SQLite sessions, stored boards, versions, idempotency records and explicit migrations | 5057 | 8080 |
| **hint** | Validates model advice and falls back when the model is slow, unavailable or wrong | 5058 | 8080 |
| **model** | Controllable simulated provider: success, validation and timeout modes | 5056 | 5056 |
| **collector** | Receives action spans and optionally forwards them to Loki; not game storage | 4319 when started separately | 4319 |

The rules in `src/Rules` and board validation in `src/Boards` have no clock, randomness or I/O. Randomness enters through the board generator's injected source. The fixed `reference` board still wins with East, East, South, South and score 10; generated 7 × 7 boards collect three treasures and use a computed move budget with a floor of 30.

## Request flow

```mermaid
flowchart LR
    Browser["Browser"] -->|"HTTPS via Harbour"| API["game-api"]
    API --> Store["session-store"]
    Store --> DB[("SQLite · retained PVC")]
    API --> Hint["hint"]
    Hint --> Gateway["NGINX egress gateway"]
    Gateway --> Model["Simulated model"]
    API -. "Action spans" .-> Collector["collector"]
    Collector -.-> Loki["Loki / Grafana"]
```

Harbour, the gateway, Loki and Grafana are deployment components in the GitOps repo. The simulated model is also inside Minikube, in its own namespace; the enforced gateway path represents the boundary to an outside provider.

| Concern | How it is handled |
|---|---|
| **Move integrity** | Session versions, ETag / If-Match and Idempotency-Key replay; the state and replay record commit together. |
| **Encryption** | ECDH P-256, HKDF-SHA256 and AES-256-GCM using built-in cryptography. Method, path and move-safety headers are bound into request authenticated data. |
| **Resilience** | Timeouts and circuit breakers; store reads and selected transient model failures retry. Store writes and the game-api-to-hint call do not automatically retry. |
| **Failure visibility** | Correlation ids in responses and stdout, plus action spans sent through the collector. Edge access records and exported spans reach Loki; general service stdout is inspected with kubectl logs. |
| **Predictable recovery** | Session-store is the only runtime database owner. Additive migrations and reviewed image rollback retain the PVC; candidate compatibility still needs verification. |

Encryption is not player authentication. The deployment is a local demo with loopback access; an application-layer handshake does not authenticate the internal HTTP hop against an active attacker. See [architecture and boundaries](docs/architecture.md).

## Build and test

Use the SDK selected by `global.json`, Node.js, Python with PyYAML, and Bash. The [runbook](docs/runbook.md#prerequisites) explains version checks and optional container/mutation tooling without changing global SDK or Git settings.

```bash
dotnet --version
dotnet tool restore
bash scripts/run-tests.sh all
```

The full gate runs style probes, all six .NET suites, Node/Python checks, workflow YAML validation and the local HTTP integration runner. The integration runner creates its own temporary SQLite database and stops its processes when finished; it is not a persistent game launcher.

| Command | Scope |
|---|---|
| `bash scripts/run-tests.sh probes` | Deliberate style violations must fail with their expected diagnostic. |
| `bash scripts/run-local.sh` | Real HTTP integration against the temporary local service stack. |
| `bash scripts/run-mutation.sh all` | Seven pure-logic mutation targets; break threshold 70%. |
| `GFQ_SMOKE_ALLOWED=yes bash scripts/smoke-containers.sh` | Build and exercise five local container images using disposable storage. |

For a game already deployed in Minikube, run `bash scripts/play.sh` from the GitOps checkout. A plain curl request cannot call encrypted game routes as a player; health checks stay plain. [API contract](docs/api-endpoints.md) · [Testing and build rules](docs/testing.md).

## CI, publish and rollback

CI validates and publishes images. Argo CD applies the reviewed desired state from the separate GitOps repository.

| Workflow | Trigger | Responsibility |
|---|---|---|
| [ci.yml](.github/workflows/ci.yml) | Pull request, or called by publish | Build/test, vulnerability gate, pinned actions, Containerfile checks and native container smoke/scans. |
| [publish.yml](.github/workflows/publish.yml) | Push to main or published release | Run CI, publish five amd64/arm64 images, verify platform indexes and move `release` only for an approved version release. |
| [mutation.yml](.github/workflows/mutation.yml) | Changes to scoped logic/tests, or manual dispatch | Stryker checks and current-run reports at the 70% threshold. |
| [rollback.yml](.github/workflows/rollback.yml) | Manual dispatch with an existing version | Validate the five versioned images and move their `release` tags after approval. |

**Release approval.** Create the `release` environment with the owner as **required reviewer**, then set the repository variable `RELEASE_ENVIRONMENT_READY=true`. The jobs that move release tags check that variable and wait for approval. On a normal push, `move-release-tag` is skipped by design; publication does not by itself deploy the new images.

Image Updater watches approved `release` tags and writes the GitOps `image-updates` branch. The owner opens and reviews its PR; merging main lets Argo deploy by digest. Version tags are not overwritten. [Release and rollback runbook](docs/runbook.md#release-and-rollback).

Dependabot proposes weekly NuGet, GitHub Actions and configured container-base updates. A successful Dependabot update job means the proposal was prepared; its PR still needs application CI and review. Base-image changes can also require updates to version-specific cleanup paths and smoke controls. See [dependency-update review](docs/runbook.md#dependency-update-review). Native build artifacts, image inventories and local development tools have separate verification scopes.

## Verification and progress

The recorded [v0.1.0 release](https://github.com/islandawolfe-02/Golden-Fleece-Quest-Services/releases/tag/v0.1.0) and [main CI run 47828507604](https://github.com/islandawolfe-02/Golden-Fleece-Quest-Services/actions/runs/47828507604) passed at source revision `328f1f8` on 2026-12-07: **680 .NET tests, 87 Node checks, 12 Python checks and HTTP integration**. That is a dated baseline, not a permanent security clearance. The artifact-policy helper is now included as four additional Python regression tests; current verification is recorded in [the revamp evidence](evidence/mac/2026-12-10-backend-docs-and-artifact-tests.txt).

All five release images were published for amd64 and arm64. The [2026-12-05 runtime evidence](evidence/mac/2026-12-05-runtime-images.txt) records the Mac container and scan scope; the [project status](https://github.com/islandawolfe-02/Golden-Fleece-Quest/blob/main/PROJECT-STATUS.md) links the later deployment and GitOps verification. Image scan results apply to their inventory, architecture and database at execution time.

On 2026-12-10, [security PR #15](https://github.com/islandawolfe-02/Golden-Fleece-Quest-Services/pull/15) updated the three .NET runtime images' Ubuntu libc packages and Collector's Alpine SQLite library. PR CI and mutation checks passed. The [main publication run](https://github.com/islandawolfe-02/Golden-Fleece-Quest-Services/actions/runs/48408289042) then passed on its second attempt at source `1fa4a16`, publishing all five images for both platforms. The first attempt failed in an existing telemetry test; its cause remains unconfirmed. See [the current verification record](evidence/mac/2026-12-10-runtime-security-docs.txt).

| Delivery point | Status recorded on 2026-12-10 |
|---|---|
| `v0.1.0` | Latest published version release; retained as the existing release baseline. |
| `sha-1fa4a1620210` | Patched commit-tagged images published for amd64 and arm64. |
| `v0.1.1` | Planned security release; its version tag and GitHub release have not been created. |
| GitOps rollout | New backend release digests still need approval, scans and a reviewed GitOps merge. |

### Technical blockers resolved

| What got in the way | What changed | Evidence |
|---|---|---|
| Containerfile checks behaved differently on macOS | Portable matching and regression fixtures made real rule failures observable. | [Mac checks](evidence/mac/2026-12-03-mac-containerfile-check.txt) |
| Mutation-tool invocation did not match the installed command | The runner uses the pinned local tool correctly and keeps separate target reports. All seven targets met the unchanged 70% threshold. | [Runner correction](evidence/mac/2026-12-03-mac-mutation-runner.txt), [scores](evidence/mutation-survivors.md) |
| Unused npm/pip inventories caused runtime image findings | Minimal model/collector runtimes remove unused package managers; assessed OS fixes and fresh architecture-specific scans accompany the candidates. | [Runtime images](evidence/mac/2026-12-05-runtime-images.txt) |
| Fresh OS advisories invalidated an earlier image-scan result | Exact libc and SQLite package updates passed the local image gate and hosted security-fix CI. Commit-tagged replacement images are published; version release and rollout are separate steps. | [Security update verification](evidence/mac/2026-12-10-runtime-security-docs.txt) |
| Solution-level scans did not cover local .NET tools | dotnet-ef and Stryker received separate NuGet inventory scans rather than being treated as application packages. | [Tool inventories](evidence/mac/2026-12-03-local-tool-scans.txt) |
| CI retained more diagnostic output than needed | Regular CI keeps only its new failure log; mutation reports are scoped to the current run/attempt. Retention is one day, with regression tests now tracked. | [Policy evidence](evidence/mac/2026-12-07-artifact-policy.txt), [tests](tests/Programs/test_artifact_policy.py) |

The remaining operational limits are explicit: a single writer and single-node storage, in-memory secure keys, no player accounts, separate local-tool scan coverage and deployment-specific recovery drills. Historical transcripts retain their original outcomes; current instructions and results live in the linked documents.

## Documentation

| Document | Purpose |
|---|---|
| **[Runbook](docs/runbook.md)** | Prerequisites, build/test, container checks, releases, logs, storage and troubleshooting. |
| **[Architecture](docs/architecture.md)** | Service boundaries, settings, encryption, persistence and owned helper-program changes. |
| **[API endpoints](docs/api-endpoints.md)** | Public/internal contracts; the contract tests validate the endpoint tables. |
| **[Testing and build rules](docs/testing.md)** | Suite map, source/style gates, mutation commands and evidence scope. |
| **[Mutation ledger](evidence/mutation-survivors.md)** | Recorded scores, killed survivors and accepted residual cases. |
| **[Fallback board](boards/README.md)** | Hand-checked 7 × 7 layout and its move budget. |
| **[Project overview](https://github.com/islandawolfe-02/Golden-Fleece-Quest)** | The whole system, the frontend and the GitOps deployment. |

---

<p align="center"><strong>Golden Fleece Quest</strong> · <a href="LICENSE">Apache-2.0</a><br>The browser asks. The server decides. Git records what runs.</p>
