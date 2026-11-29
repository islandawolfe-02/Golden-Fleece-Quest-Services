#!/usr/bin/env bash
# Every `uses:` in a workflow must be pinned to a 40-character commit SHA (a tag can be moved to other code).
# A local action (a path starting with ./) is part of this repo and is fine. The word TBD in the pin is a placeholder: it is
# PENDING (the real SHA needs the network), never a pass.
# It also reports a placeholder image digest (@sha256:TBD) anywhere in a workflow, in a run: line too, as PENDING.
# Usage: check-actions-pinned.sh [workflow.yml ...]     (no argument: .github/workflows/*.yml)
# Exit codes: 0 all pinned; 1 a rule is broken (rule=action-not-pinned-to-sha, rule=file-missing); 3 only placeholders are left.
set -u
cd "$(dirname "$0")/.."

fails=0
pendings=0

check_file() {
  local file="$1" line reference number=0
  if [ ! -f "$file" ]; then
    echo "FAIL $file: rule=file-missing: the workflow file does not exist"
    fails=$((fails + 1))
    return
  fi
  while IFS= read -r line; do
    number=$((number + 1))
    # Step 20b: an image digest that is still a placeholder (for example the scanner image in a run: line) is PENDING too, because
    # no other gate reads run: lines. A comment line is skipped.
    if [[ "$line" != [[:space:]]*"#"* && "$line" == *"@sha256:TBD"* ]]; then
      echo "PENDING $file:$number: rule=digest-pin-placeholder: an image digest is still a placeholder (network)"
      pendings=$((pendings + 1))
    fi
    # Only real step lines: optional "- ", then uses: and the value; a comment after the value is dropped.
    if [[ "$line" =~ ^[[:space:]]*(-[[:space:]]+)?uses:[[:space:]]*([^[:space:]#]+) ]]; then
      reference="${BASH_REMATCH[2]}"
      if [[ "$reference" == ./* ]]; then
        continue
      elif [[ "$reference" == *@TBD* ]]; then
        echo "PENDING $file:$number: rule=action-pin-placeholder: $reference needs its real 40-character SHA (network)"
        pendings=$((pendings + 1))
      elif ! [[ "$reference" =~ @[0-9a-f]{40}$ ]]; then
        echo "FAIL $file:$number: rule=action-not-pinned-to-sha: $reference is not pinned to a 40-character commit SHA"
        fails=$((fails + 1))
      fi
    fi
  done <"$file"
}

if [ "$#" -eq 0 ]; then
  set -- .github/workflows/*.yml
fi

for file in "$@"; do
  check_file "$file"
done

if [ "$fails" -gt 0 ]; then
  echo "FAIL: $fails action(s) not pinned"
  exit 1
fi
if [ "$pendings" -gt 0 ]; then
  echo "PENDING: no rule is broken, $pendings placeholder(s) wait for the network (exit 3 is not a pass)"
  exit 3
fi
echo "PASS: every action is pinned to a commit SHA"
exit 0
