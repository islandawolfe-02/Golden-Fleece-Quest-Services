#!/usr/bin/env bash
# Start the split system as it is today (session-store, the supplied Node model, the hint service, game-api) on a new
# temporary database, run the supplied HTTP runner against it, stop everything. Exit code = the runner's.
set -u
cd "$(dirname "$0")/.."

API_PORT=5055    # same default port as the supplied "serve" command
MODEL_PORT=5056  # the supplied Node model default (plan 3.1)
HINT_PORT=5058   # plan 3.1: the hint service local port
STORE_PORT=5057  # plan 3.1: the session-store's local port
WORK=$(mktemp -d)
trap 'kill $(jobs -p) 2>/dev/null; rm -rf "$WORK"' EXIT

# A server already on a port would be tested by mistake instead of the one started here.
for port in $API_PORT $MODEL_PORT $HINT_PORT $STORE_PORT; do
  if curl -s -o /dev/null "http://127.0.0.1:$port/"; then
    echo "Port $port is already in use; stop that server first."
    exit 1
  fi
done

# wait_for_health <name> <port> <log file>: wait up to 90 seconds for /health, or print the log and stop.
wait_for_health() {
  local name="$1" port="$2" log="$3"
  for _ in $(seq 1 90); do
    if curl -fs "http://127.0.0.1:$port/health" >/dev/null; then
      return 0
    fi
    sleep 1
  done
  echo "The $name did not answer /health within 90 seconds. Its log:"
  cat "$log"
  return 1
}

dotnet build GoldenFleece.slnx -c Release -v quiet || exit 1

# The session-store owns the database. The migration runs first, as the init container will do in the cluster.
# GAME_DB is given to the session-store commands only (inline), so game-api never sees the database path.
DB_FILE="$WORK/game.db"
GAME_DB="$DB_FILE" dotnet src/SessionStore/bin/Release/net10.0/SessionStore.dll --migrate || exit 1

GAME_DB="$DB_FILE" TRAINING_FAILURES=1 LAB_ENV=local \
  dotnet src/SessionStore/bin/Release/net10.0/SessionStore.dll --urls "http://127.0.0.1:$STORE_PORT" >"$WORK/store.log" 2>&1 &
HINT_PORT=$MODEL_PORT HINT_MODE=success node hint-server/server.mjs >"$WORK/model.log" 2>&1 &
MODEL_URL="http://127.0.0.1:$MODEL_PORT" LAB_ENV=local \
  dotnet src/Hint/bin/Release/net10.0/Hint.dll --urls "http://127.0.0.1:$HINT_PORT" >"$WORK/hint.log" 2>&1 &
SESSION_STORE_URL="http://127.0.0.1:$STORE_PORT" HINT_URL="http://127.0.0.1:$HINT_PORT" TRAINING_FAILURES=1 LAB_ENV=local \
  dotnet src/GameApi/bin/Release/net10.0/GameApi.dll --urls "http://127.0.0.1:$API_PORT" >"$WORK/api.log" 2>&1 &

wait_for_health "session-store" "$STORE_PORT" "$WORK/store.log" || exit 1
wait_for_health "hint" "$HINT_PORT" "$WORK/hint.log" || exit 1
wait_for_health "game-api" "$API_PORT" "$WORK/api.log" || exit 1
BASE_URL="http://127.0.0.1:$API_PORT" TRAINING_FAILURES=1 dotnet tests/HttpRunner/bin/Release/net10.0/HttpRunner.dll
