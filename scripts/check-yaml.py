"""Parses every YAML file it is given and prints one line per problem. Used by scripts/check-yaml.sh.

Exit codes: 0 all parse; 1 a file is missing or does not parse; 3 PyYAML cannot be imported (PENDING, never a pass).
"""
import sys

if len(sys.argv) < 2:
    print("FAIL: rule=yaml-input-missing: provide at least one YAML file")
    sys.exit(1)

try:
    import yaml
except ImportError:
    print("PENDING: PyYAML cannot be imported, so no YAML file was parsed (exit 3 is not a pass)")
    sys.exit(3)

failed = 0
for path in sys.argv[1:]:
    try:
        with open(path, encoding="utf-8") as handle:
            list(yaml.safe_load_all(handle))
    except (OSError, yaml.YAMLError) as error:
        first_line = str(error).replace("\n", " ")
        print(f"FAIL {path}: rule=yaml-parse-error: {first_line}")
        failed += 1
if failed:
    print(f"FAIL: {failed} YAML file(s) do not parse")
    sys.exit(1)
print("PASS: every YAML file parses")
