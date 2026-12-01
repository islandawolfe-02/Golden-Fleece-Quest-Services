# AGENTS.md — Golden-Fleece-Quest-Services (P5 "Golden Fleece Quest")

Guidance for an AI coding agent (e.g. Codex) working in this repository on the owner's Mac. Read it before
changing anything. This is the **backend showcase**: treat it carefully.

## What this repo is
Three C# microservices on **.NET 10** (`net10.0`):
- **game-api** — the game rules, move checks, request id / rate / size limits, telemetry, and an app-layer
  encrypted browser channel.
- **session-store** — owns the data: **SQLite via EF Core**, expand-then-contract migrations, the only service
  that touches the database.
- **hint** — the authoritative adapter in front of the supplied **Node model** (`model/server.mjs`), which simulates
  an external AI hint provider. A small Python **collector** ships action spans.

The pure rules live in `src/Rules` and `src/Boards` (no I/O, no randomness, no clock — keep them pure).

## Golden rules (do not break)
- **Commit as the owner, locally only:** `git config user.name "islandawolfe-02"` and
  `git config user.email "353726955+islandawolfe-02@users.noreply.github.com"`. **Never `--global`.**
- **Never add attribution:** no `Co-Authored-By:` trailer, no "Generated with …" line, no tool or agent names in any
  commit, PR or file.
- **One branch per change:** `<type>/<short-summary>` (feat/fix/test/refactor/chore/docs/build/ci). Commit, test,
  then `git switch main && git merge --no-ff <branch>`. **Keep** merged branches. Conventional Commits.
- **TDD:** a failing test first (keep the RED evidence), then the smallest change that passes.
- **Beginner-readable + Week-4 C# standards:** plain descriptive names, one job per function, simple `if`/`for`
  (not dense LINQ one-liners), named constants (no magic numbers), a short why-comment per function. Simple never
  means dropping validation, error handling, security or tests.
- **No new NuGet package without an ADR.** Only maintained, exactly-pinned, non-vulnerable versions; prove it with
  `dotnet list package --vulnerable --include-transitive`.
- The server is the sole judge of game state. Keep the supplied contracts and the `reference` board behaviour.

## Build & test (macOS arm64, .NET 10)
- **FIRST, once:** the Mac's Homebrew SDK is 10.0.400 but this repo pins the SDK in `global.json`. If `dotnet`
  can't find the pinned SDK, edit `global.json` by hand: `"version": "10.0.100"`, `"rollForward": "latestFeature"`.
  The repo code must **never** change `global.json`.
- Full gate: `bash scripts/run-tests.sh all` (unit suites + the HttpRunner integration test).
- Run locally: `bash scripts/run-local.sh` (builds, then serves on 127.0.0.1 — see the script for ports).
- Mutation testing: `bash scripts/run-mutation.sh` (Stryker.NET, break threshold 70; pure-logic projects).
- Containers (Mac only): `bash scripts/smoke-containers.sh` builds and smoke-tests the `linux/arm64` images.

## Encryption (ADR-0019)
game-api requires an app-layer encrypted channel on the browser routes (ECDH P-256 → HKDF-SHA256 → AES-256-GCM).
The code is in `src/GameApi/SecureChannel/`. The wire contract — including **Amendment 2** (the request AAD binds
`If-Match` + `Idempotency-Key`) and the **known-answer test vector** — is `adr/0019-*.md`; both this repo and the web
repo must agree on every byte. `AesGcm.IsSupported` is checked at start-up. Before calling the feature done on the
Mac, run the macOS crypto smoke-check in ADR-0019 §"Mac and cross-platform" (`DeriveRawSecretAgreement`, `HKDF`,
`AesGcm` with a 16-byte tag). If `DeriveRawSecretAgreement` is unsupported, STOP and tell the owner — do not work
around it.

## This is the Mac
Unlike the owner's work laptop, the Mac is where images are built and the cluster runs. Binding `0.0.0.0` inside
Containerfiles and Kubernetes manifests is expected here. Do not copy any "127.0.0.1 only / never build images"
rule from other notes — that was a work-laptop policy.
