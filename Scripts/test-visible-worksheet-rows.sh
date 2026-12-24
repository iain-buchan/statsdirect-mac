#!/bin/bash
# Console only. The worksheet bridge uses Node with the same reader as the grid.
set -euo pipefail
cd "$(dirname "$0")/.."
driver="$PWD/Tests/visible-worksheet-rows.swift"
grid="$PWD/Tests/visible-worksheet-rows.mjs"
if [[ $# -eq 1 ]]; then cd "$1"; fi   # optional comparison checkout
work="$(mktemp -d "${TMPDIR:-/tmp}/sd-visible.XXXXXX")"
trap 'rm -rf "$work"' EXIT
swiftc -Onone -module-cache-path "${SWIFT_MODULECACHE_PATH:-$work/cache}" \
  Sources/{Snapshot,RunRecordR,PropensityRecordReader,DerivedWorksheet}.swift "$driver" -o "$work/driver"
"$work/driver" "$work" "$grid"
