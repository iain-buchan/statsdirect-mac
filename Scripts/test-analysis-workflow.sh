#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/.."
ROOT="$PWD"
source Scripts/native-build-flags.sh
BASE="${1:-$ROOT/StatsDirect.app}"
TEST_WORK="$(mktemp -d "$ROOT/.build/analysis-workflow.XXXXXX")"
trap 'bash "$ROOT/Scripts/forget-test-app.sh" "$TEST_WORK"; rm -rf "$TEST_WORK"' EXIT   # the driver, its copy of the app and its module cache are not kept after the run
TEST_APP="$TEST_WORK/StatsDirect Analysis Workflow Test.app"
python3 - "$TEST_WORK" <<'PY'
from pathlib import Path
import sys
source=Path('Sources/main.swift').read_text()
Path(sys.argv[1],'Viewer.swift').write_text(source[:source.rindex('MainActor.assumeIsolated {')])
PY
SOURCES=()
for source in Sources/*.swift; do
  if [[ "$source" != 'Sources/main.swift' ]]; then SOURCES+=("$source"); fi
done
swiftc "${STATSDIRECT_SWIFT_FLAGS[@]}" -emit-executable -module-name StatsDirectTest -emit-module-path "$TEST_WORK/StatsDirectTest.swiftmodule" -target arm64-apple-macosx14.0 -module-cache-path .build/swift-cache "${SOURCES[@]}" "$TEST_WORK/Viewer.swift" Tests/analysis-workflow-driver.swift Tests/worksheet-ux-driver.swift Tests/worksheet-commands-driver.swift -o "$TEST_WORK/driver" -framework Cocoa -framework WebKit -framework PDFKit -framework Security
cp -cR "$BASE" "$TEST_APP"
EXECUTABLE="$(/usr/libexec/PlistBuddy -c 'Print :CFBundleExecutable' "$TEST_APP/Contents/Info.plist")"
cp "$TEST_WORK/driver" "$TEST_APP/Contents/MacOS/$EXECUTABLE"
rsync -a --delete Content/ "$TEST_APP/Contents/Resources/Content/"
/usr/libexec/PlistBuddy -c "Set :CFBundleIdentifier com.statsdirect.viewer.analysisworkflowtest.${TEST_WORK##*.}" "$TEST_APP/Contents/Info.plist"
/usr/libexec/PlistBuddy -c 'Set :CFBundleName StatsDirect Analysis Workflow Test' "$TEST_APP/Contents/Info.plist"
codesign --force --sign - "$TEST_APP"
python3 -B Tests/excel_copy.py "$TEST_WORK/excel-copy.bin"
export STATSDIRECT_EXCEL_COPY="$TEST_WORK/excel-copy.bin"
printf 'Test app: %s\n' "$TEST_APP"
"$TEST_APP/Contents/MacOS/$EXECUTABLE" -NSApplicationCrashOnExceptions YES --run-tests "${@:2}"
