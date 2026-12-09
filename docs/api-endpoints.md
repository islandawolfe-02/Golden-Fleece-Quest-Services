# API endpoints

Every endpoint of the three C# services and of the two supplied helper programs, with its purpose, body, answers and error codes. The route tables describe the implementation and are executable input to the contract suite. Operational commands are in [the runbook](runbook.md); service boundaries and settings are in [architecture](architecture.md). The tests in `tests/Contract.Tests` read the tables of the three services and compare them with the OpenAPI document each service serves, so a status written here that the service does not declare, or a route the service has that is not written here, fails the build.

Rules for the tables (the contract test depends on them):
- A table is read only when its second column is `` `METHOD /path` ``. The heading decides the service: `## S1.` is `game-api`, `### P2a-built` is `session-store`, `### P2b` is `hint`. No other table may use that second-column shape.
- Statuses in the errors column are a number followed by the code in backticks, for example 429 `TOO_MANY_REQUESTS`. Health rows list no error statuses.
- The OpenAPI routes are kept out of the tables on purpose (see "OpenAPI documents").

JSON is camelCase. Every error body is `{ "code": string, "message": string, "requestId": string }`, never a stack trace. Every response carries `X-Request-Id`, `X-Lab-Release` and `X-Lab-Environment`.

## S1. game-api (the public API, port 8080) - 8 endpoints

All paths are the supplied ones, unchanged. `GET /` is not served: the browser page ships in the web repository.

| # | Method and path | Purpose | Request body | Success | Errors | Mutates state? |
|---|---|---|---|---|---|---|
| 1 | `GET /api/boards/{id}` | read a board definition | none | 200, the Board: `id`, `name`, `width`, `height`, `start`, `walls`, `treasures`, `exit`, `initialMoves`. For `reference`: 3 by 3, start (0,0), one wall (1,1), treasure `t1` at (2,0) worth 10, exit (2,2), `initialMoves` 6 | 404 `NOT_FOUND` for any id except `reference` (the `random-7x7` board lives in its session, so this route stays reference-only); 429 `TOO_MANY_REQUESTS` (the `reads` policy) | no |
| 2 | `POST /api/sessions` | start a new game | `{ "boardId": "reference" }` or `{ "boardId": "random-7x7" }` | 201, headers `Location: /api/sessions/{sessionId}` and `ETag: "0"`, body is the session envelope. For `random-7x7` the envelope carries a freshly generated board (10 walls, 3 treasures worth 10, start (0,0), exit (6,6)) and `state.movesRemaining` equal to the board's computed budget. The seed is stored with the session and never returned | 400 `INVALID_REQUEST` (not a JSON object, broken JSON, or `boardId` is not a string); 404 `NOT_FOUND` (`boardId` is neither `reference` nor `random-7x7`; nothing is stored); 413 `PAYLOAD_TOO_LARGE` (body over 1 KB); 429 `TOO_MANY_REQUESTS` (the `starts` policy); 503 `STORE_UNAVAILABLE`; 500 `SAVE_FAILED` (injected fault only); 500 `INTERNAL_ERROR` | yes (adds a session) |
| 3 | `GET /api/sessions/{id}` | read the stored session (the independent check) | none | 200, session envelope, header `ETag: "<version>"` | 404 `NOT_FOUND`; 429 `TOO_MANY_REQUESTS` (`reads`); 503 `STORE_UNAVAILABLE`; 500 `INTERNAL_ERROR` | no |
| 4 | `POST /api/sessions/{id}/actions` | try one move | `{ "type": "move", "direction": "north" \| "east" \| "south" \| "west" }`. Optional headers: `If-Match: "<digits>"` or `*`; `Idempotency-Key: <1 to 64 of A-Z a-z 0-9 . _ ->` | 200, the updated session envelope, saved in one transaction, header `ETag: "<new version>"`. A replay (same key, same request) returns the first answer unchanged, with the first answer's `ETag` and `Idempotent-Replayed: true`, and makes no second move | 400 `INVALID_REQUEST` (body shape, a malformed `If-Match`, or a malformed `Idempotency-Key`); 404 `NOT_FOUND`; 412 `STALE_VERSION` (the `If-Match` version is not the stored one, or another writer saved first); 409 `ILLEGAL_ACTION` (wall or edge, on the reference board only; a generated board wrecks the voyage instead, see below); 409 `GAME_COMPLETE` (the game is already won or lost); 413 `PAYLOAD_TOO_LARGE` (body over 1 KB); 429 `TOO_MANY_REQUESTS` (the `moves` policy); 422 `IDEMPOTENCY_KEY_REUSED` (the key was used for another request or session); 500 `SAVE_FAILED`; 503 `STORE_UNAVAILABLE`; 500 `INTERNAL_ERROR` | yes on success only; a rejection changes nothing and stores no key |
| 5 | `POST /api/sessions/{id}/hint` | advice on the next move, from the server's own stored state | body ignored; any client state is ignored | 200 `{ "hint": { "action": { "type": "move", "direction": "east" }, "explanation": "<up to 160 characters>" } or null, "source": "model" or "fallback", "requestId": "<id>", "stateVersion": <int> }`. `stateVersion` is the budget minus the moves left (the moves made so far). Nothing else from the hint service is passed on | 404 `NOT_FOUND`; 413 `PAYLOAD_TOO_LARGE`; 429 `TOO_MANY_REQUESTS` (the `hints` policy); 503 `HINT_UNAVAILABLE` (hint service unreachable, a non-2xx answer, a 200 that is not JSON, an answer over 16 KB, the breaker open, or the 3 s attempt timeout); 503 `STORE_UNAVAILABLE`; 500 `INTERNAL_ERROR` | no (a hint never changes the game) |
| 6 | `GET /health` | readiness: the process only, no database check | none | 200, text `Healthy` | none | no |
| 7 | `GET /healthz` | same text as `/health` | none | same | none | no |
| 8 | `POST /api/secure/handshake` | agree a secret key with the browser before any game call (ADR 0019) | plain JSON `{ "v": 1, "clientPublicKey": "<65-byte uncompressed P-256 point, base64url>" }` | 200 `{ "v": 1, "secureSessionId": "<32 lower-case hex>", "serverPublicKey": "<65 bytes, base64url>", "salt": "<32 bytes, base64url>", "expiresInSeconds": 1800 }` | 400 `INVALID_REQUEST` (not JSON, `v` missing, not a number or not 1, key not 65 bytes, first byte not `0x04`, point not on the curve); 413 `PAYLOAD_TOO_LARGE` (over 1 KB); 429 `TOO_MANY_REQUESTS` (the `handshakes` policy, 20 per 10 s) | adds an in-memory key record (no database write); when 1000 are held, expired ones are dropped first, then the least recently used |

**Secure channel (ADR 0019).** Rows 1 to 5 above require it: header `X-Secure-Session: <secureSessionId>`, a POST body `{ "v": 1, "iv": "<12 bytes>", "ct": "<ciphertext then tag>" }` with `Content-Type: application/vnd.gfq.secure+json`, and every answer from these routes (errors from the rules and storage included) in the same envelope. The bodies in the rows above are the PLAIN bodies inside the encryption. Extra answers, in plain bodies: 400 `ENCRYPTION_REQUIRED` (no header, or a POST that is not the secure type); 401 `SECURE_SESSION_UNKNOWN` (malformed, unknown, expired after 30 minutes idle, or evicted; the browser shakes hands again and resends once); 400 `DECRYPTION_FAILED` (one message for every envelope or tag failure); 413 `PAYLOAD_TOO_LARGE` (an encrypted body over 2 KB). The encrypted request is also bound to the plain `If-Match` and `Idempotency-Key` headers (amendment 2): its additional data is `GFQ1`, the method, the path, the `If-Match` value (or empty) and the `Idempotency-Key` value (or empty), each on its own line, so a captured move replayed with another key or a changed `If-Match` is a 400 `DECRYPTION_FAILED`, and the same key is the normal idempotent replay (the stored plain answer, encrypted again; no second move). The response additional data stays `GFQ1`, the method and the path, and an encrypted answer echoes `X-Secure-Session`. The 30-minute idle time restarts only after a successful decrypt (a POST); a GET never restarts it. `/health`, `/healthz` and `/openapi/v1.json` stay plain.

**Session envelope** (success body of rows 2, 3 and 4): `{ "sessionId": "<32 hex>", "boardId": "reference", "state": { "position": { "x": 0, "y": 0 }, "movesRemaining": 6, "score": 0, "collected": [], "status": "playing" }, "board": { ... }, "id": "<same as sessionId>" }`. `status` is `playing`, `won` or `lost`. The `board` is the session's own board; there is never a `seed`.

**Order of checks on an action:** (0) in the middleware, before any body is read: the rate limit (429) and the body size limit (413); (1) body shape, 400; (2) `If-Match` malformed, 400; (3) `Idempotency-Key` malformed, 400; (4) key already stored: the same request replays the first answer, another request or session is 422; (5) session unknown, 404; (6) `If-Match` different from the stored version, 412; (7) rules, 409; (8) save in one transaction with the version loaded in (5) as the expected version: 200, or 412 if another writer saved first, or the stored replay if a rival with the same key won. 412 comes before 409. Steps 1 to 7 only read, so every rejection leaves the stored state unchanged.

**Order on a hint:** rate limit 429 and size 413 first, then load the stored session (404, or 503 when the store is down), ask the hint service with the stored board and state (the browser body is never read), 503 `HINT_UNAVAILABLE` if it returned nothing, then add `requestId` and `stateVersion`.

**Rule reasons to API codes:** on the reference board `WALL` and `EDGE` give `ILLEGAL_ACTION` (generated boards: see the next paragraph); `GAME_COMPLETE` gives `GAME_COMPLETE`.

**Move outcomes on a generated board (step 21, owner decision D6):** on `random-7x7` a move into a rock (`WALL`) or off the edge (`EDGE`) is not refused: it wrecks the voyage. The answer is 200 with the session envelope and a new `ETag`; position, score, collected and `movesRemaining` stay as they were, `status` becomes `lost`, and the version goes up by one. A key stores and replays it like any accepted move. A wreck is recognised from the state alone: `status` is `lost` and `movesRemaining` is above 0 (a voyage that ran out of moves has 0). Any move after it is 409 `GAME_COMPLETE`. A malformed move is still 400. On the `reference` board nothing changes: `WALL` and `EDGE` give 409 `ILLEGAL_ACTION` and the state is unchanged, so criterion 2 is shown there.

**Injected fault:** `SAVE_FAILED` is reachable only with the request header `X-Training-Failure: after-write` and `TRAINING_FAILURES=1` in both `game-api` and `session-store`. Nothing is committed.

**Store errors seen by `game-api`:** a refused, slow, busy or breaker-open store is 503 `STORE_UNAVAILABLE`. A 429 from the store is also 503, with the store's `Retry-After` (seconds or an HTTP date, clamped to 1 to 60 seconds). A 413 from the store means the two services disagree about a limit, so `game-api` logs an error and answers 500 `INTERNAL_ERROR`; the 413 of `game-api` means only that the player's own body is over 1 KB. A store 412 becomes 412 `STALE_VERSION`, a store 422 becomes 422 `IDEMPOTENCY_KEY_REUSED`, a store `SAVE_FAILED` becomes 500 `SAVE_FAILED`, and anything else is 500 `INTERNAL_ERROR`.

**Limits (per route policy, per 10 seconds, no queue, not per client):** `moves` 60, `hints` 20, `reads` 200, `starts` 20. `/health` and `/healthz` are never limited. A 429 carries `Retry-After` (seconds, at least 1). Only one move runs at a time.

**Error codes:** `INVALID_REQUEST`, `NOT_FOUND`, `ILLEGAL_ACTION`, `GAME_COMPLETE`, `SAVE_FAILED`, `HINT_UNAVAILABLE`, `INTERNAL_ERROR`, `STALE_VERSION` (412), `IDEMPOTENCY_KEY_REUSED` (422), `STORE_UNAVAILABLE` (503), `PAYLOAD_TOO_LARGE` (413), `TOO_MANY_REQUESTS` (429). Internal only: `SESSION_EXISTS` (409).

**Request id:** an incoming `X-Request-Id` matching `^[A-Za-z0-9._-]{1,64}$` is reused, otherwise `req-` plus 12 hex characters. It is sent to the other services and written in every log line of the request.

**Action span:** `game.action` wraps every `POST /api/sessions/{id}/actions`, including a request refused by a limit, with the tags `requestId`, `status`, `outcome`, `traceId` and `durationMs`.

**Timeouts:** hint service: 3 s per attempt (5 s backstop on the client). Store: reads 1 s per try with 2 retries (3.5 s in total), writes 2 s and never retried; the circuit breaker opens at a failure ratio of 0.5 after 3 calls and stays open for 10 s.

## S2. Model (Node, port 5056; the simulated outside AI behind the egress gateway) - 2 endpoints

Plain HTTP and JSON, supplied and patched in `model/server.mjs`. It listens on `127.0.0.1` unless the environment variable `LISTEN_HOST` names another IPv4 address (the pod sets `0.0.0.0`; a bad value exits with code 2). The mode comes from `HINT_MODE` (`success` is the default, `validation`, `timeout`); the deadline is `HINT_DEADLINE_MS`, default 400 ms.

| # | Method and path | Purpose | Request body | Success | Errors | Mutates state? |
|---|---|---|---|---|---|---|
| 1 | `POST /api/hint` | ask the simulated model for a move; it validates the answer and falls back itself | `{ "board": {...}, "state": {...}, "stateVersion": <int> }`, at most 16 KB | 200 `{ "hint": { "action": { "type": "move", "direction": "..." }, "explanation": "..." } or null, "source": "model" or "fallback", "requestId": "<id>" }` | 400 `INVALID_REQUEST` (not JSON, or a board or state with the wrong shape); 413 `PAYLOAD_TOO_LARGE` (body over 16 KB); 404 `NOT_FOUND` (any other path); 500 `INTERNAL_ERROR` (any other failure; the process keeps running) | no |
| 2 | `GET /healthz` | liveness and readiness | none | 200 text `Healthy` | none | no |

Modes: `success` heads for the next uncollected treasure, else the exit (source `model`); `validation` answers the impossible direction `up` and passes it on as a model answer, so the C# hint service is the one that rejects it; `timeout` answers after four times the deadline, loses the race and falls back (source `fallback`). The image default is `success`.

## S3. Collector (Python, port 4319; telemetry only) - 3 endpoints

Supplied and patched in `collector/collector.py`. It listens on `127.0.0.1` unless `LISTEN_HOST` names another IPv4 address, as the model does.

| # | Method and path | Purpose | Request body | Success | Errors | Mutates state? |
|---|---|---|---|---|---|---|
| 1 | `POST /v1/action-spans` | receive action spans from the API exporter | a JSON object or a list of objects (`ts`, `job`, `session`, `name`, `spanId`, `spanStatus`, `spanDurationMs`, `requestId`, `status`, `outcome`, `traceId`, `durationMs`), sent with a numeric `Content-Length` of at most 1 MB | 202 `{ "accepted": N, "fileFull": false }`. Items that are not JSON objects are skipped and not counted | 400 `INVALID_REQUEST` (a missing, negative or non-integer `Content-Length`; bad JSON; a body that is neither an object nor a list); 413 `PAYLOAD_TOO_LARGE` (over 1 MB); 404 `NOT_FOUND` (other paths) | appends one JSON line per record to the span file, and with `--loki` also pushes to Loki. Not game state |
| 2 | `GET /healthz` | health | none | 200 `{ "status": "Healthy", "loki": ... }` | none | no |
| 3 | `GET /mock/query?requestId=<id>` | LOCAL MOCK: answers from its own file when no `--loki` is set; it is not Grafana or Loki evidence | none | the matching records | 404 `NOT_FOUND` | no |

The span file stops growing at 50 MB: new records are then not written to it, the reply says `"fileFull": true` and a warning is printed. A Loki push still happens when `--loki` is set.

## P2. The internal services

### P2a-built. session-store (internal API, port 8080, ClusterIP only) - 6 endpoints

Only this service owns the SQLite file. Errors use `{ code, message, requestId }`. Wire shapes: `StoredSession { sessionId, boardId, state, board, version }`, `CreateSessionRequest { sessionId, boardId, state, board, failAfterWrite, seed }`, `SaveMoveRequest { state, failAfterWrite, expectedVersion, idempotency }`. A route id or key that is not a safe id (`^[A-Za-z0-9._-]{1,64}\z`) is 400 `INVALID_REQUEST`. A body must be sent as JSON (another content type is 400).

| # | Method and path | Purpose | Request body | Success | Errors | Mutates state? |
|---|---|---|---|---|---|---|
| 1 | `POST /internal/sessions` | store a new session | `{ sessionId, boardId, state, board, failAfterWrite, seed }`. `seed` is optional (a whole number or null); it is written to the `Seed` column and never returned. Ids and status must be non-blank, the board well formed, `board.id` equal to `boardId`, the state must fit the board, and the board must obey the board rules | 201, `Location: /internal/sessions/{sessionId}`, body `{ sessionId, boardId, state, board, version }` (`version` is 0) | 400 `INVALID_REQUEST` (broken JSON, a missing field, a malformed board, a state that does not fit, or a board that breaks the board rules such as `EXIT_UNREACHABLE`; nothing is stored); 409 `SESSION_EXISTS`; 413 `PAYLOAD_TOO_LARGE` (body over 32 KB); 429 `TOO_MANY_REQUESTS` (backstop, 1000 per 10 s); 503 `STORE_UNAVAILABLE` (the write lock was not got within 1 s; nothing is stored); 500 `SAVE_FAILED` (injected fault only) | yes |
| 2 | `GET /internal/sessions/{id}` | read the stored session | none | 200 `{ sessionId, boardId, state, board, version }`. A row from before the board column reads as the reference board. Never a `seed` | 404 `NOT_FOUND`; 400 `INVALID_REQUEST` (the id is not a safe id); 429 `TOO_MANY_REQUESTS`; 500 `INTERNAL_ERROR` (a damaged row) | no |
| 3 | `POST /internal/sessions/{id}/moves` | save the new state after an accepted move, in one transaction | `{ state, failAfterWrite, expectedVersion, idempotency }`. `expectedVersion` is optional (null means no compare; negative is 400). `idempotency` is optional: `{ key, bodyHash, responseStatus, responseBody }` with a safe-id `key`, a `bodyHash` of 64 lowercase hex characters, a `responseStatus` of 200 and a `responseBody` that is a JSON object of at most 16384 characters | 200 with the stored session (the version is the NEW one). A replay is also 200, with the header `Idempotent-Replayed: true` and the stored answer instead of a session; nothing is written | 400 `INVALID_REQUEST` (shape, negative `expectedVersion`, a bad idempotency record, a bad id, or a state that does not fit this session's board); 404 `NOT_FOUND`; 412 `STALE_VERSION` (the stored version is not `expectedVersion`, or a race was lost); 413 `PAYLOAD_TOO_LARGE` (body over 32 KB); 429 `TOO_MANY_REQUESTS`; 422 `IDEMPOTENCY_KEY_REUSED` (the key is stored for another session or another `bodyHash`); 503 `STORE_UNAVAILABLE` (the write lock was not got within 1 s); 500 `SAVE_FAILED` (rolls back the move and the key) | yes (the session row with the version plus 1, and the key row, in one transaction; keys older than 24 h are deleted in the same write) |
| 4 | `GET /health` | readiness; queries the `Sessions` table | none | 200 text `Healthy` | none | no |
| 5 | `GET /healthz` | same handler | none | same | none | no |
| 6 | `GET /internal/idempotency/{key}` | read a remembered key | none | 200 `{ sessionId, bodyHash, responseStatus, responseBody, resultVersion }` | 404 `NOT_FOUND` (unknown, or older than 24 h); 400 `INVALID_REQUEST` (the key breaks the key rule); 429 `TOO_MANY_REQUESTS` | no |

**Order inside the store on a save (one transaction):** (1) take the write lock first; (2) session unknown, 404; (3) key already stored: the same session and hash is a replay, anything else is 422; (4) the state must fit the stored board (400); (5) `expectedVersion` given and different, 412; (6) write the state, raise the version by one, add the key row, delete old keys; (7) save (the `Version` column is a concurrency token, so a lost race is 412); (8) the injected failure, if asked, rolls everything back; (9) commit. A database still busy after the 1 s wait is 503 `STORE_UNAVAILABLE`, not 412. `game-api` always sends the version it loaded as `expectedVersion`.

Command, not a route: `dotnet SessionStore.dll --migrate` applies the migrations and exits; without `GAME_DB` it prints `--migrate needs GAME_DB=<absolute path>.` and exits with code 2. Serving without `GAME_DB` prints `GAME_DB is required` and exits with code 2.

### P2b. hint (internal API, port 8080, ClusterIP only) - 3 endpoints

`POST /internal/hint` reads `{ board, state, stateVersion }`, sent as JSON. The request is checked with the same board rules as the session-store: a complete board of at most 7 by 7 with at most 10 walls and 3 treasures, everything on the grid, a state with a position on the grid and not on a wall, known collected ids, `movesRemaining` from 0 to the budget, a score that is not negative and a `stateVersion` that is not negative. Any failure is 400 `INVALID_REQUEST` and the model is not asked. The service asks the model only when at least one direction is permitted (north, east, south, west order); with none, the answer is `hint: null`, `source: "fallback"` and the model is not called. The model answer is used only when its direction is permitted and its explanation is not blank and at most 160 characters; otherwise `source` is `fallback` with the reason `validation`, `timeout` or `unavailable` and the explanation `Fallback (<why>): <dir> is the first permitted direction in N, E, S, W order.` The model is reached at `POST {MODEL_URL}/api/hint` (the egress gateway in the cluster).

| # | Method and path | Purpose | Request body | Success | Errors | Mutates state? |
|---|---|---|---|---|---|---|
| 1 | `POST /internal/hint` | validated advice, with fallback; reads no storage | `{ board, state, stateVersion }` built by `game-api` from the stored session | 200 `{ hint: { action: { type: "move", direction }, explanation } or null, source: "model" or "fallback", fallbackReason: null or "validation" or "timeout" or "unavailable", requestId }`. `game-api` does not copy `fallbackReason` into its public answer | 400 `INVALID_REQUEST`; 413 `PAYLOAD_TOO_LARGE` (body over 16 KB); 429 `TOO_MANY_REQUESTS` (backstop, 200 per 10 s) | no |
| 2 | `GET /health` | readiness (the process only) | none | 200 `Healthy` | none | no |
| 3 | `GET /healthz` | same handler | none | same | none | no |

How the hint service reads the model's answer: 200 an answer; 504 or its own timeout `timeout`; 403 is logged as an error (a gateway configuration fault) and is `unavailable`; 429, 502, 503 after one retry, a refused connection and an open breaker are `unavailable`.

## P3. Egress gateway

The hint service reaches the model only through the egress gateway, which allows one route (`POST /api/hint`) and refuses everything else with 403 and an audit log line. Gateway answers the hint service can see: 403 (destination not allowed), 413 (body over the gateway cap), 429 (gateway rate limit), 502 (model unreachable), 504 (gateway read timeout, set below the model's own 400 ms deadline plus margin). The gateway adds no field to the public API, and the browser never reaches it.

## P4. Optional move-safety headers

| Behaviour | Where | What the client sees |
|---|---|---|
| `ETag` response header | session GET, start and action success | the session version as a quoted whole number, for example `"3"` |
| `If-Match` request header | actions (optional) | a stale version gives 412 `STALE_VERSION` with nothing changed; absent means the supplied behaviour |
| `Idempotency-Key` request header | actions (optional; the UI sends one per click) | same key and same request: the stored answer is replayed with `Idempotent-Replayed: true` and no second move; same key and a different request: 422 `IDEMPOTENCY_KEY_REUSED`. Keys are kept 24 hours |
| `Retry-After` | 429, and 503 `STORE_UNAVAILABLE` when the breaker is open or the store sent one | seconds to wait |

Example: first `POST /api/sessions/{id}/actions` with `Idempotency-Key: k1` and `{ "type": "move", "direction": "east" }` gives 200 and `ETag: "1"`; the same request again gives the same 200 body with `Idempotent-Replayed: true`. The same key with `south` gives 422. An `If-Match: "0"` after that move gives 412.

The public API has no session move-history endpoint. The browser keeps its local ship log; stored session state remains authoritative. The optional headers above do not remove the encrypted-channel requirement.

## P5. Rejections by the edge and the service layer (defence in depth)

Each response carries `X-Request-Id`. None mutates state, and the next GET shows the stored state unchanged.

| Status | Layer | When | Headers | Body |
|---|---|---|---|---|
| 429 Too Many Requests | edge NGINX `limit_req` | above the edge rate | `Retry-After`, `X-Request-Id` | JSON `{ code, message, requestId }` |
| 429 Too Many Requests | service rate limiter | above the limits in S1 (store 1000 and hint 200 per 10 s as a backstop); health routes never | `Retry-After` (seconds, at least 1), `X-Request-Id` | `{ "code": "TOO_MANY_REQUESTS", "message": "Too many requests; nothing was changed. Try again shortly.", "requestId": "<id>" }` |
| 413 Content Too Large | edge NGINX `client_max_body_size` | body above the edge limit | `X-Request-Id` | JSON `{ code, message, requestId }` |
| 413 Content Too Large | service size limit (`Content-Length` check, plus the server limit for chunked bodies) | body above 2 KB encrypted / 1 KB after decryption (`game-api`), 32 KB (`session-store`), 16 KB (`hint`) | `X-Request-Id` | `{ "code": "PAYLOAD_TOO_LARGE", "message": "The request body is too large; nothing was changed.", "requestId": "<id>" }` |

These are the configured limits, not a measured production-capacity claim. Capacity testing should identify its request mix, concurrency and host resources. The `game-api` limit is per policy, not per client, because all traffic comes from the edge address; the per-client limit is the edge `limit_req`.

## P6. Edge routing

The browser uses one origin, `https://localhost:<port>` (a port-forward to NGINX, with a local certificate). Services stay ClusterIP.

| Public path | Goes to | Purpose |
|---|---|---|
| `/` | files inside the NGINX pod (the React build) | serve the app; it keeps the supplied element ids and honours `?boardId=reference` |
| `/api/...` | `game-api` over HTTP, the S1 paths unchanged | the game operations |

NGINX sets `X-Request-Id` from `$request_id`, echoes it, passes `traceparent`, limits the request size (413), applies `limit_req` (429 with `Retry-After`), ends TLS and logs JSON lines with the request id. No game logic lives there.

## OpenAPI documents

Each service serves the OpenAPI document generated from its own routes (`Microsoft.AspNetCore.OpenApi`). The route is `GET /openapi/v1.json` on `game-api`, `session-store` and `hint`. It is not under `/api` (the edge never forwards it), is not listed in its own document, does not change state and answers 200 JSON. Every route has a name, a success type and its error statuses (one shared error body: `code`, `message`, `requestId`). A body is declared with the content type `*/*`, because declaring a content type makes the framework answer a bare 415 before our code runs, and our routes answer a wrong content type with 400 `INVALID_REQUEST` in the one error shape. The statuses in a document are a superset of the tables above.

## Contract test (`tests/Contract.Tests`)

It reads this file and checks that every documented route and status exists in the matching OpenAPI document, and that every route of each document is documented. It needs the tables to follow the rules at the top of this file.
