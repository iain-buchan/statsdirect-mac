#!/bin/bash
# Builds the formula engine's tests and runs them all, in programs beside one another, then the tests of the writer that
# puts typed formulas into a workbook, and of the worksheet's own model with the engine, through the app's engine library
# (FullEngine/build.sh or build.sh makes it).
# Usage: test.sh [programs beside one another, default the number of processors, 6 at most]
# DOTNET names the .NET 10 SDK's executable when it is not on the PATH, and NODE that of Node. Nothing is fetched from the network.
set -euo pipefail
root="$(cd "$(dirname "$0")/.." && pwd)"
work="${STATSDIRECT_BUILD_WORK:-$root/.build}/formula-tests"
mkdir -p "$work"
export FORMULA_DOTNET="${FORMULA_DOTNET:-${DOTNET:-$(command -v dotnet)}}" FORMULA_HOME="${FORMULA_HOME:-$work}"
processors="$(sysctl -n hw.ncpu 2>/dev/null || getconf _NPROCESSORS_ONLN)"
parts="${1:-$((processors < 6 ? processors : 6))}"
/bin/sh "$root/FormulaEngine/build.sh" Tests
program="$root/FormulaEngine/Tests/bin/Release/net10.0/StatsDirect.Formulas.Tests.dll"
rm -f "$work"/part-*.log
running=()
for ((k = 1; k <= parts; k++)); do
  FORMULA_TEST_PART="$k/$parts" "$FORMULA_DOTNET" "$program" > "$work/part-$k.log" 2>&1 &
  running+=($!)
done
failed=0
for pid in "${running[@]}"; do wait "$pid" || failed=1; done
cat "$work"/part-*.log > "$work/all.log"
grep '^FAIL' "$work/all.log" | cut -c1-600 || true
grep ' tests passed, ' "$work/all.log"
# With one program the tests end with this check themselves.
if [[ "$parts" -gt 1 ]]; then
  FORMULA_TEST_COVERED="$work/all.log" "$FORMULA_DOTNET" "$program" | grep '^FAIL\| tests passed, ' || failed=1
fi
library="$root/FullEngine/publish/StatsDirectEngine.dylib"
if [[ -f "$library" ]]; then
  for name in workbook engine; do clang++ -std=c++17 -arch arm64 "$root/Tests/$name-driver.cpp" -o "$work/$name-driver"; done
  for name in array_metadata formula_authoring spill_authoring held_results precision_text saved_formulas; do
    case $name in precision_text) with=("$work/engine-driver" "$library");; saved_formulas) with=();; *) with=("$work/workbook-driver" "$library");; esac
    python3 "$root/Tests/test_$name.py" ${with[@]+"${with[@]}"} > "$work/$name.log" 2>&1 || { failed=1; tail -n 60 "$work/$name.log"; }
    echo "test_$name: $(grep -E '^Ran |^OK|^FAILED|^PASS' "$work/$name.log" | tr '\n' ' ')"
  done
  for name in typed-formulas formula-entries formula-history formula-held-edits formula-walks formula-spellings formula-readers formula-precision; do
    "${NODE:-node}" "$root/Tests/$name.mjs" "$work/workbook-driver" "$library" > "$work/$name.log" 2>&1 || { failed=1; tail -n 60 "$work/$name.log"; }
    echo "$name: $(grep -oE '(pass|fail) [0-9]+$' "$work/$name.log" | tr '\n' ' ')"
  done
else
  echo 'The app'"'"'s engine library is not built (FullEngine/build.sh): the tests of the writer did not run.' >&2
  failed=1
fi
[[ "$failed" -eq 0 ]] || { echo "FAIL: the formula engine's tests; the logs are in $work" >&2; exit 1; }
echo "PASS: the formula engine and the writer of its formulas"
