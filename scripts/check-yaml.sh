#!/usr/bin/env bash
# Every YAML file under .github/ must parse. GitHub rejects a whole workflow file for one syntax error (for example an unquoted
# step name that contains ": "), and nothing else here would notice before the first online run.
# Usage: check-yaml.sh [file.yml ...]     (no argument: every .yml and .yaml file under .github/)
# Exit codes: 0 all parse; 1 a file is missing or does not parse; 3 PENDING, PyYAML cannot be imported (never a pass).
# GFQ_PYTHON names another python3 (the self-test uses one without PyYAML).
set -eu
cd "$(dirname "$0")/.."

if [ "$#" -eq 0 ]; then
  # System Bash on macOS has no mapfile; a NUL-delimited list also keeps filenames with spaces intact.
  list_file=$(mktemp)
  trap 'rm -f "$list_file"' EXIT
  if ! find .github -type f \( -name '*.yml' -o -name '*.yaml' \) -print0 > "$list_file"; then
    echo "FAIL: rule=file-list-error: could not list YAML files under .github/"
    exit 1
  fi
  files=()
  while IFS= read -r -d '' file; do
    files+=("$file")
  done < "$list_file"
  rm -f "$list_file"
  trap - EXIT
  if [ "${#files[@]}" -eq 0 ]; then
    echo "FAIL: rule=file-missing: no YAML file found under .github/"
    exit 1
  fi
  set -- "${files[@]}"
fi

exec "${GFQ_PYTHON:-python3}" -I scripts/check-yaml.py "$@"
