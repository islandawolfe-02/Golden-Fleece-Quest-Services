# Backend runbook

For the owner operating the backend on the Mac. The backend repository builds and verifies services; the GitOps repository owns the Minikube desired state. Commands below do not require global SDK or Git configuration changes.

## Prerequisites

From the backend checkout:

```bash
dotnet --list-sdks
dotnet --version
node --version
python3 --version
python3 -c 'import yaml; print(yaml.__version__)'
dotnet tool restore
```

`global.json` selects the .NET 10 SDK with feature-band roll-forward. Keep that file as the source of truth; use an installed compatible SDK rather than editing it as part of documentation work. The Containerfiles pin their own SDK/runtime images. Native Node/Python versions can differ from those image versions.

Bash, curl and tar are used by the local harness. Docker with Buildx is needed for container checks. Mutation runs need `timeout` or `gtimeout`; Homebrew `coreutils` supplies the latter. Use GNU sed as `gsed` or via its existing scoped PATH when a command needs GNU semantics, without rewriting system tools.

## Build and verify

```bash
bash scripts/run-tests.sh all
```

Expect all six .NET suites, Node/Python checks, YAML validation and `PASS HTTP integration tests`. The style probes intentionally fail to compile with CS8600, IDE0011 and IDE1006; those expected failures prove the gates work.

For a smaller check:

```bash
bash scripts/run-tests.sh probes
bash scripts/run-local.sh
python3 -m unittest discover -s tests/Programs -p test_artifact_policy.py -v
```

The integration harness uses 127.0.0.1 ports 5055, 5056, 5057 and 5058. It refuses an occupied port, uses a new temporary SQLite database and stops its processes on exit. It is not a persistent game session and does not start the span collector. To play the deployed game, use the GitOps access instructions below.

## Container verification

```bash
docker context show
docker info --format '{{.Architecture}}'
GFQ_SMOKE_ALLOWED=yes bash scripts/smoke-containers.sh
```

The script builds five native images, runs non-root/health/storage controls and HttpRunner in disposable Docker storage, then cleans up its own resources. Its default loopback port is 18080. Check that the fixed `gfq-smoke` resource names are not already in use before running another copy.

When only registry platform verification is needed, no local image build is required:

```bash
GFQ_SMOKE_ALLOWED=yes \
GFQ_PLATFORM_CHECK_ONLY=yes \
GFQ_IMAGE_PREFIX=ghcr.io/islandawolfe-02/golden-fleece-quest-services \
GFQ_IMAGE_TAG=v0.1.0 \
bash scripts/smoke-containers.sh
```

Without an image prefix, the script prints `PENDING platform check`. It returns 3 when `CI=true`; an ordinary local run can return 0 and print `SMOKE PASS` after its native checks while registry-platform verification remains incomplete. Publication runs the platform-only phase after pushing. CI also scans its native smoke images; building an image locally is not a vulnerability assessment by itself, and publication's platform check does not scan both published architectures.

## Database migrations

The service does not create its schema implicitly. For a disposable local database, after a Release build:

```bash
dotnet build GoldenFleece.slnx -c Release
migration_dir="$(mktemp -d)"
printf 'Disposable database: %s/game.db\n' "$migration_dir"
GAME_DB="$migration_dir/game.db" \
  dotnet src/SessionStore/bin/Release/net10.0/SessionStore.dll --migrate
```

This creates a test database in the printed temporary directory; retain it only while investigating. For a new migration, use the pinned tool on a branch:

```bash
dotnet tool restore
dotnet ef migrations add YourMigrationName \
  --project src/SessionStore --startup-project src/SessionStore \
  --namespace Academy.Api.Migrations
```

Review the migration, designer and snapshot together. Preserve the supplied first migration; the tests check model/snapshot agreement and the supported older-schema case. Production migration runs through the GitOps init container with the same image and PVC as session-store. Do not run database-dropping commands against the retained volume.

## Release and rollback

As recorded on 2026-12-10, `v0.1.0` is the latest published version release. Security-fix commit `1fa4a16202107ff36426be03ebdf2ca97616ed60` has passed main publication and produced `sha-1fa4a1620210` images. `v0.1.1` is planned and has not been created. Commit-tag publication alone leaves the approved `release` tags and GitOps deployment pins unchanged.

1. Verify the protected `release` environment has the owner as required reviewer; set `RELEASE_ENVIRONMENT_READY=true` only after configuring that review gate.
2. Merge a reviewed backend change. The main workflow publishes `sha-` images after CI; its release-tag job is skipped for a normal push.
3. Select the reviewed source revision and wait for its main publication run to pass. Publish a new `vX.Y.Z` GitHub release targeting that exact revision when ready to release. The release event starts its own build and publication workflow. Wait for its CI, versioned images and platform checks, then approve the release environment. Existing version tags are not overwritten.
4. The in-cluster updater notices the approved `release` digest and writes the GitOps `image-updates` branch. Open its PR, wait for checks, review and merge it. Argo then updates the workloads.
5. Inspect Argo health, deployment images and the saved voyage before calling the release verified.

For rollback, choose an existing compatible version and run `rollback.yml` from GitHub Actions with its `version` input. Approve its release step, then review the resulting GitOps proposal. The workflow changes registry tags; Argo changes running images only after the GitOps merge. Keep the PVC and schema. A single-node volume and additive migrations do not replace a tested restore/rollback procedure.

## Dependency-update review

A green **Dependabot Updates** run means the bot prepared or refreshed a PR. Check that PR's `ci` workflow and any scoped mutation checks before merging. A merged base-image update still needs main publication, a version release and GitOps adoption to reach the cluster.

Review the whole runtime recipe when an interpreter version changes. Collector removes unused pip and ensurepip from `/usr/local/lib/python3.14/`, and its smoke control checks that those modules and launchers are absent. A Python 3.15 base uses different paths: changing only `FROM` leaves the old cleanup ineffective, because `rm -rf` accepts missing paths. Update the cleanup paths and matching smoke checks together, then rebuild, scan and verify the supported platforms.

This is the failure recorded in [Collector base-update PR #10](https://github.com/islandawolfe-02/Golden-Fleece-Quest-Services/pull/10) on 2026-12-10: the update job succeeded, while application CI failed its package-manager removal control. The proposal remains separate from the merged OS security fix, whose Collector base is still Python 3.14.10 with the explicit SQLite package update.

## Minikube access and inspection

From the GitOps checkout, run `bash scripts/play.sh`, then open `https://localhost:8443`. Use the same origin to retain the browser's saved-voyage pointer.

```bash
kubectl --context=minikube -n gf-backend get pods
kubectl --context=minikube -n gf-backend rollout status deployment/game-api --timeout=60s
kubectl --context=minikube -n gf-backend get deployments \
  -o 'custom-columns=NAME:.metadata.name,READY:.status.readyReplicas,IMAGE:.spec.template.spec.containers[*].image'
kubectl --context=minikube -n gf-backend logs deployment/game-api --since=10m --timestamps
kubectl --context=minikube -n gf-backend logs deployment/session-store --since=10m --timestamps
kubectl --context=minikube -n gf-backend logs deployment/hint --since=10m --timestamps
kubectl --context=minikube -n gf-backend logs deployment/session-store -c migrate
```

Match the deployment's image index digest with the chosen registry version. A pod's imageID can be an architecture-specific child digest, so it need not equal the multi-platform index. Keep deployment changes in Git rather than using a manual image override.

For Grafana, keep this terminal open:

```bash
kubectl --context=minikube -n gf-observability \
  port-forward --address 127.0.0.1 svc/grafana 3000:3000
```

Open `http://127.0.0.1:3000/d/p5-request-trace`. Paste a request id for its access records/action span, or leave it blank for traffic charts. Read general .NET stdout separately with kubectl logs. Grafana uses anonymous Viewer access; it is not an admin-editing session.

## Stored sessions

```bash
kubectl --context=minikube -n gf-backend get pvc session-data
kubectl --context=minikube -n gf-backend exec deployment/session-store -c session-store -- ls -lh /data
```

Session rows have no automatic expiry. Stop/start retains the Minikube PVC; deleting the profile, cluster or storage can destroy it. The browser stores only a session pointer; use Resume or Load session to read the authoritative saved state. Secure-key expiry and 24-hour move-key retention are separate lifetimes.

SQLite uses WAL files while active. A live copy of `game.db` alone is not a consistent backup of recent writes; use a SQLite-aware backup procedure. Any database inspection must be read-only, and restore drills must preserve the original volume until the replacement has been verified.

## Troubleshooting

| Symptom | Check and action |
|---|---|
| SDK selection fails | Compare `dotnet --list-sdks`, `dotnet --version` and `global.json`. Install/use a compatible SDK; do not change global settings to hide the mismatch. |
| PyYAML cannot import | Run the Python import in prerequisites with the same interpreter used by the test command. |
| Integration port is busy | Stop the earlier local harness/process, then rerun; do not test a different server accidentally. |
| Plain game request returns 400 | Game routes require the encrypted channel. Use the browser or the integration client's handshake, not a plaintext curl body. |
| 401 secure-session unknown | The browser re-handshakes after expiry/restart. This does not mean the stored voyage was deleted. |
| 412 stale version | Reload the server state before deciding on another move. Do not force a stale write. |
| Store is unavailable | Read session-store health/logs and its migrate init-container output; inspect the PVC. A timeout can leave the result unknown, so reconcile with a read/idempotent retry. |
| Hint source is fallback | Inspect the reason and model/gateway path. Fallback is a supported outcome, not a failed move. |
| Dependabot is green but its PR is red | Read the PR's application CI jobs. For an interpreter update, check version-specific cleanup and smoke paths as well as the new base digest. |
| Image scan finds a new HIGH or CRITICAL advisory | Identify the affected image/package and fixed version; rebuild and scan the replacement, repeat runtime controls, then publish and adopt its digest through GitOps. Earlier green scans are dated evidence. |
| Post-merge tests fail before images are published | Read the first failed job and assertion. Preserve the failure; a single diagnostic rerun can distinguish recurrence, but a green retry does not establish the original cause. |
| Mutation command fails at startup | Restore the pinned tools and check timeout/gtimeout; use `dotnet dotnet-stryker` through the runner. |
| Chart has no records | Check the time range, collector endpoint, sidecar delivery and request-id filter. An empty chart is not proof of no traffic. |

## Diagnostic retention

Regular CI uploads only the current failed run's test log, mutation reports are scoped by run id/attempt, and build records expire after one day. The regression tests protect those settings. Raw local reports are generated output and stay outside normal commits; summaries identify source revision, command, date, architecture and scope. Actual account billing/retention settings remain the owner's responsibility.

See the [API contract](api-endpoints.md), [test guide](testing.md) and [GitOps runbooks](https://github.com/islandawolfe-02/Golden-Fleece-GitOps/tree/main/docs) for their authoritative procedures.
