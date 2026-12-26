#!/bin/bash
# Propensity Scores and Regression in the real application: the tab among the other documents, the worked example of the
# Help page, and Continue in R (which needs R: R_SCRIPT, else /usr/local/bin/Rscript). Offline. The data are the public
# teaching data of the Example workbook. Set STATSDIRECT_PROPENSITY_TEST_KEEP to an unused .app path to prepare the test
# host only, then run its executable with --run-tests.
set -euo pipefail
cd "$(dirname "$0")/.."
ROOT="$PWD"
BASE="${1:-$ROOT/StatsDirect.app}"
KEEP="${STATSDIRECT_PROPENSITY_TEST_KEEP:-}"
[[ -f "$BASE/Contents/Info.plist" ]] || { echo "Missing base app: $BASE" >&2; exit 2; }
if [[ -n "$KEEP" && ( "$KEEP" != *.app || -e "$KEEP" || -L "$KEEP" ) ]]; then
  echo 'STATSDIRECT_PROPENSITY_TEST_KEEP must name an unused .app path.' >&2
  exit 2
fi
mkdir -p .build
TEST_WORK="$(mktemp -d "$ROOT/.build/propensity.XXXXXX")"
trap 'bash "$ROOT/Scripts/forget-test-app.sh" "$TEST_WORK"; rm -rf "$TEST_WORK"' EXIT
TEST_APP="$TEST_WORK/StatsDirect Propensity Test.app"
# No user packages are needed for this suite.
export STATSDIRECT_R_FOLDER="$TEST_WORK/R" STATSDIRECT_R_WORKING_FOLDER="$TEST_WORK"
mkdir -p "$STATSDIRECT_R_FOLDER/R Library"
touch "$STATSDIRECT_R_FOLDER/R Library/.unused"
source Scripts/native-build-flags.sh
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
swiftc "${STATSDIRECT_SWIFT_FLAGS[@]}" -emit-executable -module-name StatsDirectTest \
  -emit-module-path "$TEST_WORK/StatsDirectTest.swiftmodule" -target arm64-apple-macosx14.0 \
  -module-cache-path .build/swift-cache "${SOURCES[@]}" "$TEST_WORK/Viewer.swift" \
  Tests/Propensity/driver.swift Tests/Propensity/tab-checks.swift Tests/Propensity/suggestion-checks.swift Tests/Propensity/review-checks.swift \
  Tests/Propensity/example-checks.swift -o "$TEST_WORK/driver" \
  -framework Cocoa -framework WebKit -framework PDFKit -framework Security
cp -cR "$BASE" "$TEST_APP"
PLIST="$TEST_APP/Contents/Info.plist"
EXECUTABLE="$(/usr/libexec/PlistBuddy -c 'Print :CFBundleExecutable' "$PLIST")"
cp "$TEST_WORK/driver" "$TEST_APP/Contents/MacOS/$EXECUTABLE"
rsync -a --delete Content/ "$TEST_APP/Contents/Resources/Content/"
FIXTURES="$TEST_APP/Contents/Resources/PropensityFixtures"
mkdir -p "$FIXTURES"
cp FullEngine/Upstream/tests/Propensity/fixtures/{lalonde.csv,matching-reference.txt} "$FIXTURES/"
python3 Tests/Propensity/date-fixtures.py "$FIXTURES"
/usr/libexec/PlistBuddy -c "Set :CFBundleIdentifier com.statsdirect.viewer.propensitytest.${TEST_WORK##*.}" "$PLIST"
/usr/libexec/PlistBuddy -c 'Set :CFBundleName StatsDirect Propensity Test' "$PLIST"
if [[ -n "$KEEP" ]]; then
  mkdir -p "$(dirname "$KEEP")"
  mkdir "$KEEP"
  cp -cR "$TEST_APP/Contents" "$KEEP/"
  printf 'Prepared %s/Contents/MacOS/%s --run-tests\n' "$KEEP" "$EXECUTABLE"
  exit 0
fi
"$TEST_APP/Contents/MacOS/$EXECUTABLE" --run-tests | tee "$TEST_WORK/checks.log"
grep -Eq '^PASS: Propensity Scores and Regression checks \([0-9]+\)$' "$TEST_WORK/checks.log"
