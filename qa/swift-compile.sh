#!/usr/bin/env bash
# Linux Swift driver toolchains can fail before compilation with a non-ASCII TMPDIR.
# Keep the candidate tree and test fixtures on the caller's original paths.
set -euo pipefail
[[ $# -gt 0 ]] || { echo "Pass the Swift compiler and its arguments." >&2; exit 2; }
compiler_tmp=$(mktemp -d /tmp/labarchive-swift.XXXXXXXX)
trap 'rm -rf "$compiler_tmp"' EXIT
TMPDIR="$compiler_tmp" TMP="$compiler_tmp" TEMP="$compiler_tmp" "$@"
