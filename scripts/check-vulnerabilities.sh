#!/usr/bin/env bash
# Fails when the NuGet vulnerability scan reports a High or Critical package. `dotnet list package --vulnerable` exits 0 even
# when it finds something, so the OUTPUT is read here. Moderate and Low rows are shown as WARN and do not fail (plan section 8).
# A scan that could not reach its sources gives no verdict: that is PENDING (exit 3), never a pass.
# Usage: check-vulnerabilities.sh [recorded-output.txt]   (no argument: runs the scan on GoldenFleece.slnx, which needs the network)
# Exit codes: 0 no High or Critical; 1 rule=high-or-critical-vulnerability; 3 no verdict.
set -u
cd "$(dirname "$0")/.."

if [ "$#" -ge 1 ]; then
  if [ ! -f "$1" ]; then
    echo "FAIL $1: rule=file-missing: the recorded output does not exist"
    exit 1
  fi
  output="$(cat "$1")"
else
  output="$(dotnet list GoldenFleece.slnx package --vulnerable --include-transitive 2>&1)"
fi

# A row of the report: "> Package ... <Severity> https://...". Top-level rows and transitive rows both end in severity and URL.
severe_rows="$(grep -E '^[[:space:]]*>.*[[:space:]](Critical|High)[[:space:]]+https?://' <<<"$output")"
if [ -n "$severe_rows" ]; then
  echo "FAIL: rule=high-or-critical-vulnerability: the scan found these packages"
  echo "$severe_rows"
  exit 1
fi

mild_rows="$(grep -E '^[[:space:]]*>.*[[:space:]](Moderate|Low)[[:space:]]+https?://' <<<"$output")"
if [ -n "$mild_rows" ]; then
  echo "WARN: lower severity packages (they do not fail the gate):"
  echo "$mild_rows"
fi

# No verdict: the scan printed an error, or no project reported anything at all.
if grep -Eqi '(^|[[:space:]])error:|NU1301|Unable to load the service index' <<<"$output" || ! grep -Eq 'has no vulnerable packages|has the following vulnerable packages' <<<"$output"; then
  echo "PENDING: the scan gave no verdict (sources not reachable or no output); this is not a pass"
  exit 3
fi

echo "PASS: no High or Critical vulnerable package"
exit 0
