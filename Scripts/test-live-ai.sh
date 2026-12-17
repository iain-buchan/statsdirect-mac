#!/bin/bash
# The real Claude or Microsoft Copilot, with made-up figures. Not part of the hosted checks: a person connects in AI Options, and each
# run asks six questions on their allowance. Usage: test-live-ai.sh build|claude|copilot|forget-claude|forget-copilot <results folder>
# [StatsDirect.app]. Copilot also needs STATSDIRECT_LIVE_CopilotTenantId and STATSDIRECT_LIVE_CopilotClientId. The test copy has its own
# Keychain entries; the forget runs remove them.
set -euo pipefail
cd "$(dirname "$0")/.."
mkdir -p .build "$2"
OUT="$(cd "$2" && pwd)"; COPY="$OUT/StatsDirect Live AI Test.app"
if [[ "$1" == build ]]; then
  STATSDIRECT_TEST_KEEP_APP="$COPY" STATSDIRECT_AI_TEST_DRIVER=Tests/live-ai-driver.swift bash Scripts/test-script-ai.sh "${3:-$PWD/StatsDirect.app}"
  exit
fi
if [[ "$1" == forget-* ]]; then export STATSDIRECT_LIVE_FORGET=1; fi
export STATSDIRECT_LIVE_PROVIDER="${1#forget-}" STATSDIRECT_LIVE_RESULTS="$OUT"
"$COPY/Contents/MacOS/$(/usr/libexec/PlistBuddy -c 'Print :CFBundleExecutable' "$COPY/Contents/Info.plist")" --run-tests
