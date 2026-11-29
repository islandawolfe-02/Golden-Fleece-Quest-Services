#!/usr/bin/env bash
# Run the tests. "probes" proves the style gate: each probe project MUST fail to build, and for the
# expected reason (a restore error or a typo must not count as a pass). With no argument: probes,
# then the solution build and every test project.
set -u
cd "$(dirname "$0")/.."

# check_probe <folder> <diagnostic code that must appear in the build output>
check_probe() {
  local folder="$1" code="$2" output
  if output=$(dotnet build "tests/Probes/$folder" 2>&1); then
    echo "FAIL probe $folder: it built, so the style gate is not active"
    return 1
  fi
  if ! grep -q "$code" <<<"$output"; then
    echo "FAIL probe $folder: it failed, but not with $code"
    echo "$output" | tail -n 15
    return 1
  fi
  echo "ok   probe $folder: build failed with $code, as required"
}

run_probes() {
  local failed=0
  check_probe NullableProbe CS8600 || failed=1
  check_probe BraceProbe IDE0011 || failed=1
  check_probe NamingProbe IDE1006 || failed=1
  return $failed
}

case "${1:-all}" in
  probes) run_probes ;;
  all)
    run_probes || exit 1
    dotnet build GoldenFleece.slnx || exit 1
    dotnet test tests/Rules.Tests/Rules.Tests.csproj || exit 1
    dotnet test tests/Boards.Tests/Boards.Tests.csproj || exit 1
    dotnet test tests/Contract.Tests/Contract.Tests.csproj || exit 1
    dotnet test tests/GameApi.Tests/GameApi.Tests.csproj || exit 1
    dotnet test tests/SessionStore.Tests/SessionStore.Tests.csproj || exit 1
    dotnet test tests/Hint.Tests/Hint.Tests.csproj || exit 1
    # Step 11b: the owned LISTEN_HOST setting of the two supplied programs, with the built-in test tools only.
    node --test tests/Programs/*.test.mjs || exit 1
    python3 -m unittest discover -s tests/Programs -p "test_*.py" || exit 1
    # Step 20b: every file under .github/ must parse as YAML (exit 3 = PyYAML missing = PENDING, which is not a pass).
    bash "$(dirname "$0")/check-yaml.sh"
    yaml_exit=$?
    if [ "$yaml_exit" -eq 3 ]; then echo "PENDING: the YAML check could not run here"; elif [ "$yaml_exit" -ne 0 ]; then exit 1; fi
    bash "$(dirname "$0")/run-local.sh" ;;
  *) echo "usage: run-tests.sh [probes|all]"; exit 2 ;;
esac
