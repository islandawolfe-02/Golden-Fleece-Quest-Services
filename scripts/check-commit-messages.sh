#!/usr/bin/env bash
# Owner rule: no commit message may carry an attribution trailer or a line saying the commit was made by a tool. CI runs this on every push and pull
# request over the commits of the range.
# Usage: check-commit-messages.sh <git revision range, for example origin/main..HEAD>   (GFQ_REPO names another repository folder)
# Exit codes: 0 clean; 1 rule=attribution-in-commit-message; 2 bad usage.
set -u

if [ "$#" -ne 1 ]; then
  echo "usage: check-commit-messages.sh <revision range>"
  exit 2
fi

# Anchored to the start of a line (after any bullet, symbol or emphasis): a sentence that only contains these words in the middle is not an attribution.
# The patterns are built from two halves, so this file itself is never a match for a scan of the repository text.
coauthor="^[[:space:]]*co-authored""-by:"
generated="^[^[:alnum:]]*generated"" with[[:space:]]"

messages="$(git -C "${GFQ_REPO:-.}" log --format='%B' "$1" 2>&1)" || {
  echo "FAIL: rule=git-log-failed: $messages"
  exit 1
}

if grep -Eiq "$coauthor|$generated" <<<"$messages"; then
  echo "FAIL: rule=attribution-in-commit-message: a commit in $1 carries an attribution line"
  grep -Ein "$coauthor|$generated" <<<"$messages" | head -5
  exit 1
fi
echo "PASS: no attribution in the commit messages of $1"
exit 0
