#!/usr/bin/env bash
# Start the supplied stack as it is today (one API process plus the supplied Node hint server) on a new
# temporary database, run the supplied HTTP runner against it, stop everything. Exit code = the runner's.
set -u
cd "$(dirname "$0")/.."

API_PORT=5055   # same default port as the supplied "serve" command
HINT_PORT=5056  # the supplied hint server default
WORK=$(mktemp -d)
trap 'kill $(jobs -p) 2>/dev/null' EXIT

dotnet build GoldenFleece.slnx -c Release -v quiet || exit 1
export STORE=sqlite GAME_DB="$WORK/game.db"
dotnet src/GameApi/bin/Release/net10.0/GameApi.dll --migrate || exit 1

HINT_PORT=$HINT_PORT HINT_MODE=success node hint-server/server.mjs >"$WORK/hint.log" 2>&1 &
TRAINING_FAILURES=1 HINT_URL="http://127.0.0.1:$HINT_PORT" LAB_ENV=local \
  dotnet src/GameApi/bin/Release/net10.0/GameApi.dll --urls "http://127.0.0.1:$API_PORT" >"$WORK/api.log" 2>&1 &

for _ in $(seq 1 90); do
  curl -fs "http://127.0.0.1:$API_PORT/health" >/dev/null && break
  sleep 1
done
BASE_URL="http://127.0.0.1:$API_PORT" TRAINING_FAILURES=1 dotnet tests/HttpRunner/bin/Release/net10.0/HttpRunner.dll
