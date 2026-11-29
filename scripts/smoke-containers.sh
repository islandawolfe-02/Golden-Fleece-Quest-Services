#!/usr/bin/env bash
# The container smoke test (plan step 18). It builds the five images, starts them on one Docker network, and proves:
#   1. every image runs as a numeric non-root user,
#   2. session-store can write /data on a mounted volume as that user,
#   3. every service reports healthy through its own HEALTHCHECK,
#   4. the supplied HttpRunner passes against game-api (the whole split, in containers),
#   5. (only when GFQ_IMAGE_PREFIX is set, in CI) every pushed image lists linux/amd64 and linux/arm64.
#
# WORK-LAPTOP RULE: this script is NEVER run on the work laptop (no image is built, run or pulled there, and no port is
# published). It runs in CI or on the Mac, where the owner sets GFQ_SMOKE_ALLOWED=yes. Its status on the laptop is PENDING.
# The one published port is bound to 127.0.0.1 only. Needs Docker with buildx, plus the .NET SDK for the HttpRunner.
#
# Usage: GFQ_SMOKE_ALLOWED=yes bash scripts/smoke-containers.sh
set -u -o pipefail
cd "$(dirname "$0")/.."

if [ "${GFQ_SMOKE_ALLOWED:-}" != "yes" ]; then
  echo "refusing: this script builds and runs images, which is never done on the work laptop. CI and the Mac set GFQ_SMOKE_ALLOWED=yes."
  exit 2
fi

network="gfq-smoke-net"
volume="gfq-smoke-data"
tag="gfq-smoke"
game_api_port="${GFQ_SMOKE_PORT:-18080}" # the only published port, bound to 127.0.0.1
wait_seconds=90                          # how long a container may take to become healthy
components="game-api session-store hint model collector"
failed=0

# component -> Containerfile
containerfile_of() {
  case "$1" in
    game-api) echo "src/GameApi/Containerfile" ;;
    session-store) echo "src/SessionStore/Containerfile" ;;
    hint) echo "src/Hint/Containerfile" ;;
    model) echo "model/Containerfile" ;;
    collector) echo "collector/Containerfile" ;;
  esac
}

# Step 5: every pushed image lists both platforms.
check_platforms() {
  local name listing
  for name in $components; do
    listing="$(docker buildx imagetools inspect "$GFQ_IMAGE_PREFIX/$name:${GFQ_IMAGE_TAG:-release}" 2>&1)"
    grep -q "linux/amd64" <<<"$listing" && grep -q "linux/arm64" <<<"$listing"
    check "$name lists linux/amd64 and linux/arm64" $?
  done
}

check() {
  # check "<what is proved>" <exit code of the test>
  if [ "$2" -eq 0 ]; then
    echo "ok   $1"
  else
    echo "FAIL $1"
    failed=1
  fi
}

cleanup() {
  for name in $components; do
    docker rm -f "gfq-smoke-$name" >/dev/null 2>&1
  done
  docker network rm "$network" >/dev/null 2>&1
  docker volume rm "$volume" >/dev/null 2>&1
}
trap cleanup EXIT

# The post-push job only needs step 5, so it builds and runs nothing.
if [ "${GFQ_PLATFORM_CHECK_ONLY:-}" = "yes" ]; then
  if [ -z "${GFQ_IMAGE_PREFIX:-}" ]; then
    echo "FAIL GFQ_PLATFORM_CHECK_ONLY needs GFQ_IMAGE_PREFIX"
    exit 1
  fi
  check_platforms
  if [ "$failed" -ne 0 ]; then
    echo "SMOKE FAIL"
    exit 1
  fi
  echo "PLATFORM CHECK PASS"
  exit 0
fi

cleanup
docker network create "$network" >/dev/null || exit 1
docker volume create "$volume" >/dev/null || exit 1

for name in $components; do
  docker buildx build --load -f "$(containerfile_of "$name")" -t "$tag/$name:test" . || { echo "FAIL build of $name"; exit 1; }
done

# 1. A numeric non-root user in every image (asked from inside, so the answer is the real user, not the text of the file).
for name in $components; do
  uid="$(docker run --rm --entrypoint id "$tag/$name:test" -u 2>/dev/null)"
  [ -n "$uid" ] && [ "$uid" != "0" ]
  check "$name runs as a non-root user (uid=$uid)" $?
done

# 2. session-store writes /data as its own user (the named volume takes the owner of the image's /data folder).
docker run --rm --entrypoint sh -v "$volume:/data" "$tag/session-store:test" -c 'touch /data/write-test && rm /data/write-test'
check "session-store can write /data on a mounted volume" $?

# The migration runs first, as the init container will do in the cluster.
docker run --rm -v "$volume:/data" "$tag/session-store:test" --migrate || { echo "FAIL migration"; exit 1; }

docker run -d --name gfq-smoke-session-store --network "$network" --network-alias session-store -v "$volume:/data" -e TRAINING_FAILURES=1 "$tag/session-store:test" >/dev/null
docker run -d --name gfq-smoke-model --network "$network" --network-alias model -e HINT_MODE=success "$tag/model:test" >/dev/null
docker run -d --name gfq-smoke-collector --network "$network" --network-alias collector "$tag/collector:test" >/dev/null
docker run -d --name gfq-smoke-hint --network "$network" --network-alias hint -e MODEL_URL=http://model:5056 "$tag/hint:test" >/dev/null
docker run -d --name gfq-smoke-game-api --network "$network" -p "127.0.0.1:$game_api_port:8080" \
  -e SESSION_STORE_URL=http://session-store:8080 -e HINT_URL=http://hint:8080 -e TRAINING_FAILURES=1 "$tag/game-api:test" >/dev/null

# 3. Every container becomes healthy through its own HEALTHCHECK (which calls the plan's path).
for name in $components; do
  status=""
  for _ in $(seq 1 "$wait_seconds"); do
    status="$(docker inspect --format '{{.State.Health.Status}}' "gfq-smoke-$name" 2>/dev/null)"
    [ "$status" = "healthy" ] && break
    sleep 1
  done
  [ "$status" = "healthy" ]
  check "$name is healthy (last status: $status)" $?
done

# 4. The supplied HttpRunner against game-api.
dotnet build tests/HttpRunner/HttpRunner.csproj -c Release -v quiet >/dev/null && BASE_URL="http://127.0.0.1:$game_api_port" TRAINING_FAILURES=1 dotnet tests/HttpRunner/bin/Release/net10.0/HttpRunner.dll
check "the HttpRunner passes against game-api in containers" $?

# 5. Both platforms in the registry (needs pushed images).
platform_check_pending=0
if [ -n "${GFQ_IMAGE_PREFIX:-}" ]; then
  check_platforms
else
  echo "PENDING platform check: GFQ_IMAGE_PREFIX is not set (the publish workflow runs it after the push with GFQ_PLATFORM_CHECK_ONLY=yes)"
  platform_check_pending=1
fi

if [ "$failed" -ne 0 ]; then
  echo "SMOKE FAIL"
  exit 1
fi
# A skipped control must not read as a pass: in CI the run ends PENDING (exit 3), and the ci workflow accepts exactly that exit.
if [ "$platform_check_pending" -eq 1 ] && [ "${CI:-}" = "true" ]; then
  echo "SMOKE PENDING: the platform check did not run"
  exit 3
fi
echo "SMOKE PASS"
