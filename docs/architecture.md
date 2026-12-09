# Backend architecture

The backend serves the Golden Fleece Quest browser through Harbour. Its three C# services keep game decisions, persistence and model adaptation separate. The Node model and Python collector are small supporting programs. The whole-system diagrams live in the [project overview](https://github.com/islandawolfe-02/Golden-Fleece-Quest/blob/main/ARCHITECTURE.md).

## Service boundaries

| Component | Owns | Does not decide |
|---|---|---|
| game-api | Public routes, secure-channel keys, board generation, rules and move coordination | Database transactions or model correctness |
| session-store | Sessions, boards, seeds, versions and idempotency rows | Player intent or game rules |
| hint | Model contract, answer validation and fallback | Stored session state; it receives the authoritative board/state from game-api |
| model | Simulated provider behaviours | Whether its advice is accepted |
| collector | Bounded local action-span output and Loki forwarding | Game state |

Rules and board validation are pure libraries. Game-api generates and stores a board once; loading a session reuses that stored board. The reference board preserves the original refusal behaviour. On generated boards, a wall/edge crash is an accepted lost voyage with unchanged position, score and remaining moves, and an incremented version.

## Persistence

Session-store is the sole runtime owner of SQLite. `Sessions` holds SessionId, BoardId, StateJson, BoardJson, Seed and Version. `IdempotencyKeys` holds the request fingerprint and first response in the same transaction as the accepted move. Keys are retained for 24 hours and cleaned on write. Game sessions have no automatic expiry.

The four migrations add the initial table, stored board/seed, version and idempotency records. The service requires an explicit `--migrate` step; the GitOps init container applies it before startup. The current additive schema supports tested older images; each chosen rollback still needs compatibility checks.

A move saves with the version game-api loaded, even when If-Match is omitted. A stale version gets 412. A retained Idempotency-Key with the same session/body replays the stored answer; reuse for another request gets 422. A lost response or timeout does not prove that nothing committed: re-read or retry with the same key to reconcile the result.

In Minikube the file lives on the `session-data` PVC. Stop/start retains it; deleting the cluster or storage can destroy it. A new game adds a row rather than deleting old sessions. A PVC is not a backup.

## Encrypted browser channel

The five browser-facing game routes require a handshake and encrypted bodies: ECDH P-256, HKDF-SHA256 and AES-256-GCM, using built-in Web Crypto and .NET primitives. The shared known-answer vector tests byte-for-byte interoperability. Requests bind the method, path, If-Match and Idempotency-Key into authenticated data; responses bind method and path.

Keys live in memory, expire after 30 minutes without a successful POST decryption, and are bounded to 1000 secure sessions. GET does not refresh expiry. After restart/expiry the browser can re-handshake once; stored voyages are separate and remain on disk. Fresh encryption uses a new random IV.

This adds no player authentication. The initial handshake relies on TLS to Harbour and restricted internal routing; it is not authenticated against an active attacker on that internal HTTP hop. Response freshness and the absence of accounts remain explicit limits. The [API contract](api-endpoints.md) describes envelopes and permitted plaintext error responses.

## Resilience and observability

- Store reads have a 1 s attempt timeout, two retries and a 3.5 s total limit. Writes have a 2 s attempt timeout and no automatic retry. The store breaker uses a 30 s window, minimum throughput three, failure ratio 0.5 and a 10 s break.
- Game-api's hint call has a timeout and breaker, with no retry. The model client retries selected connection failures/502/503; a gateway timeout is not retried. Invalid advice or a model timeout yields deterministic fallback advice.
- The request gate serializes moves in each game-api process. Reads, starts and hints do not queue behind it. The store's compare-and-swap transaction remains the final consistency check.
- The edge assigns the request id; services sanitize and propagate it. Game-api exports action spans as custom JSON to `COLLECTOR_URL`, not OTLP. General service logs stay on stdout; the collector's spans and NGINX access logs reach Loki through their separate paths.
- Collector forwarding is best effort. A missing collector/Loki result is an observability gap, not proof that a game action failed or did not happen.

## Configuration

| Setting | Component | Meaning |
|---|---|---|
| `GAME_DB` | session-store | Required SQLite path; the container uses `/data/game.db`. |
| `SESSION_STORE_URL` | game-api | Required absolute HTTP(S) base URL for session-store. |
| `HINT_URL` | game-api | Hint base URL; local default `http://127.0.0.1:5058`. |
| `MODEL_URL` | hint | Required model/gateway base URL. Minikube points to the egress gateway. |
| `COLLECTOR_URL` | game-api | Optional full action-span endpoint, including `/v1/action-spans`; no exporter is registered when absent. |
| `LAB_SESSION` | game-api | Telemetry session label; default `local`. |
| `LAB_ENV` | C# services | Environment label for response/log context. |
| `RELEASE_LABEL` | C# services | Trimmed release label reported in headers; missing/blank becomes `unknown`. |
| `TRAINING_FAILURES` | game-api and session-store | Set to `1` only for the deliberate after-write/before-commit failure drill. |
| `LISTEN_HOST` | model and collector | IPv4 bind address; defaults to `127.0.0.1` for native runs and is `0.0.0.0` in container environments. |
| `HINT_MODE` | model | `success` (default), `validation`, or `timeout`. |
| `HINT_DEADLINE_MS` | model | Simulated model deadline; default 400 ms. |

## Owned helper-program changes

| Change | Location | Reason and verification |
|---|---|---|
| O19: optional LISTEN_HOST | `model/listen-host.mjs`, model server and Python collector | Makes the programs reachable through container service networking while native defaults stay loopback. Node/Python tests cover accepted and invalid IPv4 settings. |
| O13: validation-mode advice | `model/server.mjs` | Passes the deliberately impossible `up` direction to the hint service so its validator/fallback can be exercised. Success and timeout modes remain covered separately. |
| Minimal runtime images | `model/Containerfile`, `collector/Containerfile` | Remove unused npm/pip from runtime images, retaining application behaviour and the assessed OS fixes. Each build still needs its own inventory, scan and runtime controls. |

The original supplied source sections remain identifiable through owned-change markers and tests. Detailed design decisions are summarized in the [overview ADR index](https://github.com/islandawolfe-02/Golden-Fleece-Quest/blob/main/ADR.md); exact dependencies, images and policies are defined by this repository and the GitOps manifests.
