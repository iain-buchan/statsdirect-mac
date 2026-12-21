#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/.."
ROOT="$PWD"
source Scripts/native-build-flags.sh
BASE="${1:-$ROOT/StatsDirect.app}"
TEST_WORK="$(mktemp -d "$ROOT/.build/script-ai.XXXXXX")"
trap 'rm -rf "$TEST_WORK"' EXIT   # the driver, its copy of the app and its module cache are not kept after the run
TEST_APP="$TEST_WORK/StatsDirect Script AI Test.app"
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
if [[ "${STATSDIRECT_AI_TEST_DRIVER:-}" == "Tests/copilot-driver.swift" ]]; then SOURCES+=(Tests/ai-economy-benchmark.swift Tests/local-guide-workflow.swift Tests/copilot-economy.swift Tests/worksheet-economy.swift Tests/gemini-integration.swift Tests/claude-fixture.swift Tests/copilot-request-checks.swift Tests/ai-streaming-checks.swift); fi
if [[ "${STATSDIRECT_AI_TEST_DRIVER:-}" == "Tests/live-ai-driver.swift" ]]; then SOURCES+=(Tests/live-ai-columns.swift); fi
swiftc "${STATSDIRECT_SWIFT_FLAGS[@]}" -emit-executable -module-name StatsDirectTest -emit-module-path "$TEST_WORK/StatsDirectTest.swiftmodule" -target arm64-apple-macosx14.0 -module-cache-path .build/swift-cache "${SOURCES[@]}" "$TEST_WORK/Viewer.swift" "${STATSDIRECT_AI_TEST_DRIVER:-Tests/script-ai-driver.swift}" -o "$TEST_WORK/driver" -framework Cocoa -framework WebKit -framework PDFKit -framework Security
cp -cR "$BASE" "$TEST_APP"
EXECUTABLE="$(/usr/libexec/PlistBuddy -c 'Print :CFBundleExecutable' "$TEST_APP/Contents/Info.plist")"
cp "$TEST_WORK/driver" "$TEST_APP/Contents/MacOS/$EXECUTABLE"
rsync -a --delete Content/ "$TEST_APP/Contents/Resources/Content/"
/usr/libexec/PlistBuddy -c "Set :CFBundleIdentifier com.statsdirect.viewer.scriptaitest.${TEST_WORK##*.}" "$TEST_APP/Contents/Info.plist"
/usr/libexec/PlistBuddy -c 'Set :CFBundleName StatsDirect Script AI Test' "$TEST_APP/Contents/Info.plist"
# The original Script AI fixture qualifies retained RPane support. Report AI
# delegates this host with its own driver and keeps the production console mode.
if [[ "${STATSDIRECT_AI_TEST_DRIVER:-Tests/script-ai-driver.swift}" == 'Tests/script-ai-driver.swift' ]]; then
  for key in StatsDirectInteractiveRConsole StatsDirectInteractiveConsolePrototype; do
    /usr/libexec/PlistBuddy -c "Delete :$key" "$TEST_APP/Contents/Info.plist" 2>/dev/null || true
    /usr/libexec/PlistBuddy -c "Add :$key bool false" "$TEST_APP/Contents/Info.plist"
  done
fi
codesign --force --sign - "$TEST_APP"
printf 'Test app: %s\n' "$TEST_APP"
# Scripts/test-live-ai.sh keeps its copy, so that a second run finds the same Keychain entry.
if [[ -n "${STATSDIRECT_TEST_KEEP_APP:-}" ]]; then rm -rf "$STATSDIRECT_TEST_KEEP_APP"; cp -cR "$TEST_APP" "$STATSDIRECT_TEST_KEEP_APP"; echo "PASS: kept the test app"; exit 0; fi
if [[ "${STATSDIRECT_TEST_BUILD_ONLY:-0}" == "1" ]]; then echo "PASS: native test app compiled: $TEST_APP"; exit 0; fi
# Qualify the WebKit workflows and the native fallback in separate app sessions.
if [[ "${STATSDIRECT_AI_TEST_DRIVER:-}" == 'Tests/worksheet-ai-driver.swift' && "$#" -lt 2 ]]; then
  "$TEST_APP/Contents/MacOS/$EXECUTABLE" --run-tests --inline-worksheet-only
  "$TEST_APP/Contents/MacOS/$EXECUTABLE" --run-tests --clarification-progress-only
fi
# The streams shared with StatsDirect for Windows, for the session that checks streamed replies.
export STATSDIRECT_GEMINI_FAKE="$ROOT/Tests/gemini-fake.py"
export STATSDIRECT_TEST_STREAMS="$ROOT/Tests/Fixtures/Streams/streams.json"
"$TEST_APP/Contents/MacOS/$EXECUTABLE" --run-tests "${@:2}"
# Streamed replies from Claude and Microsoft Copilot are checked in an app session of their own.
if [[ "${STATSDIRECT_AI_TEST_DRIVER:-}" == 'Tests/copilot-driver.swift' && "$#" -lt 2 ]]; then
  "$TEST_APP/Contents/MacOS/$EXECUTABLE" --run-tests --streaming-only
  "$TEST_APP/Contents/MacOS/$EXECUTABLE" --run-tests --gemini-only
  "$TEST_APP/Contents/MacOS/$EXECUTABLE" --run-tests --measure-economy
  "$TEST_APP/Contents/MacOS/$EXECUTABLE" --run-tests --guide-workflow
fi
