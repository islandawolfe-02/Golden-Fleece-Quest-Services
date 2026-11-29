#!/usr/bin/env bash
# Mutation testing with Stryker.NET (ADR 0015) on the pure-logic code. It deliberately breaks the code ("mutants") and checks that a
# test notices; a mutant no test notices "survived" and points at a missing or weak test. The score must stay at or above the
# `break` threshold in stryker-config.json (70). Never lower it and never exclude code to pass: a survivor gets a new test, or a
# written reason in evidence/mutation-survivors.md.
#
# The run happens on a temporary COPY of the repo on the WSL disk (the tests are much slower on /mnt/c), and the reports are copied
# back to evidence/mutation/<label>-<UTC time>/ (a new folder every time; evidence is never overwritten). A target that runs
# longer than the time limit below is stopped, its output is kept, and the script reports it.
# Usage: run-mutation.sh <target>... [--break-at N]
#   targets: rules  boards  gameapi-boards  move-safety-shared  move-safety-api  voyage-rules  hint  all
# Exit code: 0 every target met the threshold; 1 a target is below it or failed; 2 bad usage.
set -u -o pipefail
set -f # the mutate globs below must reach Stryker as written, never expanded by this shell
repo="$(cd "$(dirname "$0")/.." && pwd)"
minutes_limit=45 # per target (owner: stop and report beyond about 45 minutes)

targets=()
break_at=""
while [ "$#" -gt 0 ]; do
  case "$1" in
    --break-at) break_at="${2:-}"; shift 2 ;;
    all) targets+=(rules boards gameapi-boards move-safety-shared move-safety-api voyage-rules hint); shift ;;
    rules | boards | gameapi-boards | move-safety-shared | move-safety-api | voyage-rules | hint) targets+=("$1"); shift ;;
    *) echo "usage: run-mutation.sh <rules|boards|gameapi-boards|move-safety-shared|move-safety-api|voyage-rules|hint|all>... [--break-at N]"; exit 2 ;;
  esac
done
if [ "${#targets[@]}" -eq 0 ]; then
  echo "usage: run-mutation.sh <target>... [--break-at N]"
  exit 2
fi

# Refuse the Windows disk (a copy there would be slow and would leave files on the owner's disk).
home_real="$(realpath -m "$HOME")"
case "$home_real" in
  /mnt/*) echo "refusing: HOME ($home_real) is on /mnt/, not the WSL disk"; exit 2 ;;
esac

label="${GFQ_MUTATION_LABEL:-run}-$(date -u +%Y%m%dT%H%M%SZ)"
copy="$(mktemp -d -p "$home_real" gfq-mutation.XXXXXX)" || exit 1
results="$repo/evidence/mutation/$label"

# The reports are copied back and the copy is deleted, also when a run fails or is interrupted.
cleanup() {
  if [ -d "$copy/mutation-output" ]; then
    mkdir -p "$results" && cp -r "$copy/mutation-output/." "$results/"
    echo "reports kept in: evidence/mutation/$label"
  fi
  rm -rf "$copy"
}
trap cleanup EXIT
trap 'exit 130' INT TERM

echo "tested commit: $(git -C "$repo" rev-parse --short HEAD 2>/dev/null || echo unknown) (the working tree is copied, uncommitted changes included)"
tar -C "$repo" --anchored --wildcards-match-slash --exclude=./.git --exclude=./evidence --exclude='./src/*/bin' --exclude='./src/*/obj' --exclude='./tests/*/bin' --exclude='./tests/*/obj' -cf - . | tar -C "$copy" -xf - || exit 1
cd "$copy" || exit 1
dotnet tool restore || exit 1

# run_target <name> <project file> <test projects, space separated> <mutate globs, space separated, or "">
run_target() {
  local name="$1" project="$2" tests="$3" globs="$4" args=() test_project mutate_glob first_tests=""
  args+=(--config-file "$copy/stryker-config.json" --project "$project" --output "$copy/mutation-output/$name" --skip-version-check)
  for test_project in $tests; do
    if [ -z "$first_tests" ]; then
      first_tests="$test_project"
    fi
    args+=(--test-project "$copy/tests/$test_project/$test_project.csproj")
  done
  # Stryker runs from the FIRST test project folder: from the repo root it finds GoldenFleece.slnx and refuses --test-project in solution context.
  cd "$copy/tests/$first_tests" || return 1
  for mutate_glob in $globs; do
    args+=(--mutate "$mutate_glob")
  done
  if [ -n "$break_at" ]; then
    args+=(--break-at "$break_at")
    # Stryker requires break <= low <= high, so a stricter break also lifts the two display colours to it (this only makes a run stricter).
    if [ "$break_at" -gt 80 ]; then
      args+=(--threshold-low "$break_at" --threshold-high "$break_at")
    fi
  fi
  echo "=== mutation target: $name ($(date -u +%H:%M:%S))"
  local started=$SECONDS
  timeout "${minutes_limit}m" dotnet dotnet-stryker "${args[@]}"
  local code=$?
  echo "=== $name finished with exit code $code after $(( (SECONDS - started) / 60 )) min $(( (SECONDS - started) % 60 )) s"
  if [ "$code" -eq 124 ]; then
    echo "=== $name was STOPPED after $minutes_limit minutes; its output is kept and the target needs a decision"
  fi
  return "$code"
}

failed=0
for target in "${targets[@]}"; do
  case "$target" in
    rules) run_target rules Rules.csproj "Rules.Tests" "" ;;
    boards) run_target boards Boards.csproj "Boards.Tests" "" ;;
    gameapi-boards) run_target gameapi-boards GameApi.csproj "GameApi.Tests" "Boards/*.cs" ;;
    move-safety-shared) run_target move-safety-shared Shared.csproj "SessionStore.Tests" "IdempotencyRules.cs LabHeaders.cs{19..29}" ;;
    move-safety-api) run_target move-safety-api GameApi.csproj "GameApi.Tests" "VersionTag.cs" ;;
    voyage-rules) run_target voyage-rules GameApi.csproj "GameApi.Tests" "VoyageRules.cs" ;;
    hint) run_target hint Hint.csproj "Hint.Tests" "HintAdvisor.cs HintReasons.cs HintRequestChecks.cs" ;;
  esac || failed=1
done
exit "$failed"
