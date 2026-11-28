#!/usr/bin/env bash
# Start the supplied stack as it is today (one API process plus the supplied Node hint server) on a new
# temporary database, run the supplied HTTP runner against it, stop everything. Exit code = the runner's.
set -u
cd "$(dirname "$0")/.."

API_PORT=5055   # same default port as the supplied "serve" command
HINT_PORT=5056  # the supplied hint server default
WORK=$(mktemp -d)
trap 'kill $(jobs -p) 2>/dev/null; rm -rf "$WORK"' EXIT

# A server already on a port would be tested by mistake instead of the one started here.
for port in $API_PORT $HINT_PORT; do
  if curl -s -o /dev/null "http://127.0.0.1:$port/"; then
    echo "Port $port is already in use; stop that server first."
    exit 1
  fi
done

dotnet build GoldenFleece.slnx -c Release -v quiet || exit 1
export STORE=sqlite GAME_DB="$WORK/game.db"
dotnet src/GameApi/bin/Release/net10.0/GameApi.dll --migrate || exit 1

HINT_PORT=$HINT_PORT HINT_MODE=success node hint-server/server.mjs >"$WORK/hint.log" 2>&1 &
TRAINING_FAILURES=1 HINT_URL="http://127.0.0.1:$HINT_PORT" LAB_ENV=local \
  dotnet src/GameApi/bin/Release/net10.0/GameApi.dll --urls "http://127.0.0.1:$API_PORT" >"$WORK/api.log" 2>&1 &

ready=0
for _ in $(seq 1 90); do
  if curl -fs "http://127.0.0.1:$API_PORT/health" >/dev/null; then
    ready=1
    break
  fi
  sleep 1
done
if [ "$ready" -ne 1 ]; then
  echo "The API did not answer /health within 90 seconds. api.log:"
  cat "$WORK/api.log"
  exit 1
fi
BASE_URL="http://127.0.0.1:$API_PORT" TRAINING_FAILURES=1 dotnet tests/HttpRunner/bin/Release/net10.0/HttpRunner.dll
