#!/usr/bin/env bash
# Run the candidate's acceptance checks on a Linux host with synthetic data only.
set -euo pipefail
cd "$(dirname "$0")/.."
repo=$PWD
export SWIFTC="${SWIFTC:-swiftc}"
QA_PYTHON="${QA_PYTHON:-python3}"
SOFFICE="${SOFFICE:-soffice}"
[[ "$(uname -s)" = Linux ]] || { echo "This recipe verifies the Linux Swift core, not a Mac application."; exit 2; }
if [[ "$SWIFTC" != */* ]]; then SWIFTC=$(command -v "$SWIFTC"); fi
[[ -x "$SWIFTC" ]] || { echo "Set SWIFTC to the path of a Linux Swift compiler."; exit 2; }
[[ -n "${LAB_IMAGEJ_JAR:-}" && -f "$LAB_IMAGEJ_JAR" ]] || { echo "Set LAB_IMAGEJ_JAR to the original ImageJ jar; no substitute is used."; exit 2; }
export LAB_IMAGEJ_JAR
command -v java >/dev/null
command -v "$SOFFICE" >/dev/null
"$QA_PYTHON" -c 'import openpyxl'
out=${1:-}
if [[ -z "$out" ]]; then
    mkdir -p .build
    out=$(mktemp -d "$repo/.build/acceptance.XXXXXXXX")
else
    mkdir "$out"
    out=$(cd "$out" && pwd)
fi
mkdir "$out/logs"
run() {
    local name=$1
    shift
    echo ">>> $name"
    "$@" 2>&1 | tee "$out/logs/$name.log"
}
export LAB_QA_BIN="$out/qa-editor"
run swift-core timeout 110 bash qa/check-core.sh
run imagej-macro python3 qa/check-imagej-spool.py "$LAB_IMAGEJ_JAR"
run imagej-formats python3 qa/check-imagej-formats.py "$LAB_IMAGEJ_JAR"
run imagej-start python3 qa/check-imagej-start.py "$LAB_IMAGEJ_JAR"
run fixture-generate python3 qa/create-demo-archive.py "$out/双实验样例"
run fixture-index "$out/qa-editor" --verify-demo-archive "$out/双实验样例"
run office-recalc "$QA_PYTHON" qa/verify-edited-workbook.py --editor "$out/qa-editor" --soffice "$SOFFICE" --out "$out/office"
run office-numeric "$QA_PYTHON" qa/verify-numeric-workbook.py --editor "$out/qa-editor" --soffice "$SOFFICE" --out "$out/numeric"
run office-chain "$QA_PYTHON" qa/verify-workbook-chain.py --editor "$out/qa-editor" --out "$out/chain"
run mac-source-parse bash qa/swift-compile.sh "$SWIFTC" -frontend -parse mac/*.swift
run mac-build-inputs python3 qa/build-mac-candidate.py --check-layout
printf '%s\n' "PASS Linux core, original ImageJ, synthetic archive and independent XLSX recalc. Native Mac application, WPS and Prism were not run."
