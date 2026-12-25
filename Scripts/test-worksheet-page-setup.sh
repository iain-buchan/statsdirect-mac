#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/.."
work="$(mktemp -d "${TMPDIR:-/tmp}/sd-page-setup.XXXXXX")"
trap 'rm -rf "$work"' EXIT
swiftc -Onone -module-cache-path "${SWIFT_MODULECACHE_PATH:-$work/cache}" \
  Sources/WorksheetPageSettings.swift Tests/worksheet-page-setup.swift -o "$work/test"
"$work/test"
node --test Grid/worksheet-page-setup.test.mjs Grid/{parity,worksheet-appearance,worksheet-view}.test.mjs
swiftc -Onone -module-cache-path "${SWIFT_MODULECACHE_PATH:-$work/cache}" \
  Sources/WorksheetSave.swift Tests/worksheet-save.swift -o "$work/save"
"$work/save"
