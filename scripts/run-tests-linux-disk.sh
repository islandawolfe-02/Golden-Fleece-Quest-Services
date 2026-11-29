#!/usr/bin/env bash
# Runs scripts/run-tests.sh on a temporary COPY of the working tree on the WSL disk, because the tests are much
# slower on /mnt/c. The repo itself never moves: this only copies it, tests the copy and deletes the copy.
# Usage: run-tests-linux-disk.sh [probes|all]     or     run-tests-linux-disk.sh --selftest
# The real gate is still "CI=true bash scripts/run-tests.sh all" run directly in the repo.
set -u
repo="$(cd "$(dirname "$0")/.." && pwd)"
copy=""

# The copy is always deleted, also when the tests fail or the script is interrupted.
cleanup() {
  if [ -n "$copy" ] && [ -d "$copy" ]; then
    rm -rf "$copy"
  fi
}
trap cleanup EXIT
trap 'exit 130' INT TERM

selftest() {
  local before after code
  before=$(ls -d "$HOME"/gfq-linux-copy.* 2>/dev/null | wc -l)
  # "bogus" is not a target, so run-tests.sh prints its usage and exits 2: a failing run we can predict.
  bash "$repo/scripts/run-tests-linux-disk.sh" bogus >/dev/null 2>&1
  code=$?
  after=$(ls -d "$HOME"/gfq-linux-copy.* 2>/dev/null | wc -l)
  if [ "$code" -ne 2 ]; then
    echo "SELFTEST FAIL: expected exit 2 passed through, got $code"
    return 1
  fi
  if [ "$before" -ne "$after" ]; then
    echo "SELFTEST FAIL: the copy was not deleted ($before before, $after after)"
    return 1
  fi
  echo "SELFTEST ok: a failing run passed its exit 2 through and its copy was deleted"
}

if [ "${1:-}" = "--selftest" ]; then
  selftest
  exit $?
fi

# Refuse the Windows disk: a copy there would have no speed-up and would leave files on the owner's disk.
case "$HOME" in
  /mnt/*) echo "refusing: HOME ($HOME) is on /mnt/, not the WSL disk"; exit 2 ;;
esac

copy="$(mktemp -d -p "$HOME" gfq-linux-copy.XXXXXX)" || exit 1
case "$copy" in
  /mnt/*) echo "refusing: the copy folder ($copy) is on /mnt/"; exit 2 ;;
esac

sha="$(git -C "$repo" rev-parse --short HEAD 2>/dev/null || echo unknown)"
if [ -n "$(git -C "$repo" status --porcelain 2>/dev/null)" ]; then
  echo "tested commit: $sha (dirty: the working tree has uncommitted changes)"
else
  echo "tested commit: $sha"
fi

# Copy everything except history and build output (those are rebuilt in the copy).
tar -C "$repo" --exclude=.git --exclude=bin --exclude=obj -cf - . | tar -C "$copy" -xf - || exit 1

(cd "$copy" && bash scripts/run-tests.sh "${1:-all}")
exit $?
