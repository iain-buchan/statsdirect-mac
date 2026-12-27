#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/.."
ROOT="$PWD"
export DEVELOPER_DIR="${DEVELOPER_DIR:-$(/usr/bin/xcode-select -p)}"
export STATSDIRECT_CONFIGURATION="${STATSDIRECT_CONFIGURATION:-Debug}"
source Scripts/native-build-flags.sh
/bin/bash Scripts/prepare-r-console-svg.sh
# Typecheck this large host once rather than once per primary source file.
# Debug remains unoptimised, with normal debug symbols.
if [[ "$STATSDIRECT_CONFIGURATION" == Debug ]]; then STATSDIRECT_SWIFT_FLAGS+=(-whole-module-optimization); fi
BASE="${1:-/Applications/StatsDirect.app}"
mkdir -p "$ROOT/.build"
TEST_WORK="$(mktemp -d "$ROOT/.build/r-console-integration.XXXXXX")"
trap 'rm -rf "$TEST_WORK"' EXIT
TEST_APP="$TEST_WORK/StatsDirect Console Integration Test.app"
WORKER_OUTPUT_KEY="$(printf '%s' "$TEST_APP/Contents/MacOS/RConsoleWorker" | shasum -a 256)"
WORKER_OBJECT_DIRECTORY="$ROOT/.build/r-console-worker-objects/${WORKER_OUTPUT_KEY%% *}"
cleanup() {
  if [[ "${STATSDIRECT_KEEP_CONSOLE_TEST_APP:-0}" == 1 ]]; then
    printf 'Retained diagnostic test app: %s\n' "$TEST_APP"
  else
    bash "$ROOT/Scripts/forget-test-app.sh" "$TEST_WORK"
    rm -rf "$TEST_WORK"
  fi
  rm -rf "$WORKER_OBJECT_DIRECTORY"
}
trap cleanup EXIT

python3 - "$TEST_WORK" <<'PY'
from pathlib import Path
import sys
source = Path('Sources/main.swift').read_text()
Path(sys.argv[1], 'Viewer.swift').write_text(source[:source.rindex('MainActor.assumeIsolated {')])
PY
SOURCES=()
for source in Sources/*.swift; do
  if [[ "$source" != 'Sources/main.swift' ]]; then SOURCES+=("$source"); fi
done
/usr/bin/swiftc "${STATSDIRECT_SWIFT_FLAGS[@]}" -emit-executable -module-name StatsDirectConsoleIntegration \
  -emit-module-path "$TEST_WORK/StatsDirectConsoleIntegration.swiftmodule" \
  -target arm64-apple-macosx14.0 -module-cache-path "$ROOT/.build/swift-cache" \
  "${SOURCES[@]}" "$TEST_WORK/Viewer.swift" Tests/r-console-integration-driver.swift Tests/r-console-ai-checks.swift Tests/r-console-document-checks.swift Tests/r-console-shutdown-checks.swift Tests/r-console-question-checks.swift Tests/r-console-session-checks.swift \
  -o "$TEST_WORK/driver" -framework Cocoa -framework WebKit -framework PDFKit \
  -framework Security -framework UniformTypeIdentifiers

/usr/bin/ditto --noqtn "$BASE" "$TEST_APP"
EXECUTABLE="$(/usr/libexec/PlistBuddy -c 'Print :CFBundleExecutable' "$TEST_APP/Contents/Info.plist")"
cp "$TEST_WORK/driver" "$TEST_APP/Contents/MacOS/$EXECUTABLE"
rm -rf "$TEST_APP/Contents/Resources/Content"
/usr/bin/ditto Content "$TEST_APP/Contents/Resources/Content"
/bin/bash Scripts/build-r-console-worker.sh "$TEST_APP/Contents/MacOS/RConsoleWorker"
/usr/libexec/PlistBuddy -c "Set :CFBundleIdentifier com.statsdirect.consoleintegration.${TEST_WORK##*.}" "$TEST_APP/Contents/Info.plist"
/usr/libexec/PlistBuddy -c 'Set :CFBundleName StatsDirect Console Integration Test' "$TEST_APP/Contents/Info.plist"
/usr/libexec/PlistBuddy -c 'Set :CFBundleDisplayName StatsDirect Console Integration Test' "$TEST_APP/Contents/Info.plist"
# Exercise the production startup policy: a blank workbook, with R sessions
# created only by explicit commands. The test bundle has separate preferences.
/usr/libexec/PlistBuddy -c 'Delete :StatsDirectInteractiveConsolePrototype' "$TEST_APP/Contents/Info.plist" >/dev/null 2>&1 || true
/usr/libexec/PlistBuddy -c 'Add :StatsDirectInteractiveConsolePrototype bool false' "$TEST_APP/Contents/Info.plist"
/usr/libexec/PlistBuddy -c 'Delete :StatsDirectInteractiveRConsole' "$TEST_APP/Contents/Info.plist" >/dev/null 2>&1 || true
/usr/libexec/PlistBuddy -c 'Add :StatsDirectInteractiveRConsole bool true' "$TEST_APP/Contents/Info.plist"
/usr/bin/codesign --force --sign - "$TEST_APP/Contents/MacOS/RConsoleWorker"
/usr/bin/codesign --force --sign - "$TEST_APP"
printf 'Test app: %s\n' "$TEST_APP"
"$TEST_APP/Contents/MacOS/$EXECUTABLE" -NSApplicationCrashOnExceptions YES --run-tests "${@:2}"
