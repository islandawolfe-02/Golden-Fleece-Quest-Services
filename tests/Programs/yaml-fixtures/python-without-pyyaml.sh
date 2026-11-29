#!/usr/bin/env bash
# Test helper: a python3 that cannot import PyYAML (-S leaves out the site packages).
exec python3 -S "$@"
