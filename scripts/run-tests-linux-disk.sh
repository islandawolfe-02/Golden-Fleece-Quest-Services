#!/usr/bin/env bash
# Runs scripts/run-tests.sh on a temporary COPY of the working tree on the WSL disk, because the tests are much
# slower on /mnt/c. The repo itself never moves: this only copies it, tests the copy and deletes the copy.
# Usage: run-tests-linux-disk.sh [probes|all]     or     run-tests-linux-disk.sh --selftest
# The real gate is still "CI=true bash scripts/run-tests.sh all" run directly in the repo.
# pipefail: a failing first tar of the copy pipe must fail the run, not only the second one.
set -u -o pipefail
repo="$(cd "$(dirname "$0")/.." && pwd)"
copy=""
# The selftest sets another prefix, so it never counts or touches the copy folder of a real run that is going on.
prefix="${GFQ_COPY_PREFIX:-gfq-linux-copy}"

# The copy is always deleted, also when the tests fail or the script is interrupted.
cleanup() {
  if [ -n "$copy" ] && [ -d "$copy" ]; then
    rm -rf "$copy"
  fi
}
trap cleanup EXIT
trap 'exit 130' INT TERM
trap 'exit 129' HUP

selftest() {
  local before after code
  before=$(ls -d "$HOME"/gfq-selftest.* 2>/dev/null | wc -l)
  # "bogus" is not a target, so run-tests.sh prints its usage and exits 2: a failing run we can predict.
  GFQ_COPY_PREFIX=gfq-selftest bash "$repo/scripts/run-tests-linux-disk.sh" bogus >/dev/null 2>&1
  code=$?
  after=$(ls -d "$HOME"/gfq-selftest.* 2>/dev/null | wc -l)
  if [ "$code" -ne 2 ]; then
    echo "SELFTEST FAIL: expected exit 2 passed through, got $code"
    return 1
  fi
  if [ "$before" -ne "$after" ]; then
    echo "SELFTEST FAIL: the copy was not deleted ($before before, $after after)"
    return 1
  fi
  # A HOME on the Windows disk must be refused with exit 2 before anything is copied.
  local refused
  refused=$(HOME=/mnt/x bash "$repo/scripts/run-tests-linux-disk.sh" all 2>&1)
  code=$?
  if [ "$code" -ne 2 ] || ! grep -q "refusing" <<<"$refused"; then
    echo "SELFTEST FAIL: HOME=/mnt/x must exit 2 with 'refusing', got $code"
    return 1
  fi
  echo "SELFTEST ok: a failing run passed its exit 2 through, its copy was deleted, and HOME=/mnt/x was refused"
}

if [ "${1:-}" = "--selftest" ]; then
  selftest
  exit $?
fi

# Refuse the Windows disk: a copy there would have no speed-up and would leave files on the owner's disk.
# Resolve symbolic links first, so a HOME that points into /mnt/ cannot get past the check.
home_real="$(realpath -m "$HOME")"
case "$home_real" in
  /mnt/*) echo "refusing: HOME ($home_real) is on /mnt/, not the WSL disk"; exit 2 ;;
esac

copy="$(mktemp -d -p "$home_real" "$prefix.XXXXXX")" || exit 1
copy_real="$(realpath "$copy")"
case "$copy_real" in
  /mnt/*) echo "refusing: the copy folder ($copy_real) is on /mnt/"; exit 2 ;;
esac

sha="$(git -C "$repo" rev-parse --short HEAD 2>/dev/null || echo unknown)"
if [ -n "$(git -C "$repo" status --porcelain 2>/dev/null)" ]; then
  echo "tested commit: $sha (dirty: the working tree has uncommitted changes)"
else
  echo "tested commit: $sha"
fi

# Copy everything except history and build output (those are rebuilt in the copy). The excludes are anchored to the
# top of the repo and to the project output folders, so a source folder that happens to be called bin or obj is kept.
tar -C "$repo" --anchored --wildcards-match-slash --exclude=./.git --exclude='./src/*/bin' --exclude='./src/*/obj'   --exclude='./tests/*/bin' --exclude='./tests/*/obj' -cf - . | tar -C "$copy" -xf - || exit 1

# The copy has no history, so the tracked-file check of the hygiene test is told that on purpose.
(cd "$copy" && GFQ_HISTORY_NOT_COPIED=yes bash scripts/run-tests.sh "${1:-all}")
exit $?
