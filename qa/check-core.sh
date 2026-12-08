#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
mkdir -p .build
d=$(mktemp -d "$PWD/.build/core.XXXXXXXX")
trap 'rm -rf "$d"' EXIT
python3 qa/prepare-swift.py mac "$d"
cp -R mac/Resources/OfficeTemplates "$d/"
compiler="${SWIFTC:-swiftc}"
bash qa/swift-compile.sh "$compiler" -swift-version 5 -module-cache-path "$d/cache" "$d/"*.swift mac/ImageJReceipt.swift qa/LinuxAdapters.swift qa/ReceiptCases.swift qa/FolderTargetCases.swift qa/DelimitedCases.swift qa/main.swift -o "$d/LabArchiveCoreTest"
"$d/LabArchiveCoreTest" "$@"
if [[ -n "${LAB_QA_BIN:-}" ]]; then
    dest=$LAB_QA_BIN
    mkdir -p "$(dirname "$dest")"
    candidate=$(mktemp "${dest}.XXXXXXXX")
    if ! cp "$d/LabArchiveCoreTest" "$candidate" || ! chmod 755 "$candidate" || ! mv -f "$candidate" "$dest"; then
        rm -f "$candidate"
        exit 1
    fi
fi
