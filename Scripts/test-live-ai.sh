#!/bin/bash
# The real ChatGPT, Claude or Microsoft Copilot, with made-up figures. Not part of the hosted checks: a person connects in AI Options, and each
# run asks about sixteen questions on their allowance (STATSDIRECT_LIVE_PART=scripts or panes asks fewer; methods asks only for the
# method that fits each of fifteen made-up selections, as Windows' LiveAI.cs does, and STATSDIRECT_LIVE_ONLY_METHODS narrows those). Usage: test-live-ai.sh build|chatgpt|claude|copilot|forget-claude|forget-copilot <results folder>
# [StatsDirect.app]. Copilot also needs STATSDIRECT_LIVE_CopilotTenantId and STATSDIRECT_LIVE_CopilotClientId. The test copy has its own
# Keychain entries; the forget runs remove them. ChatGPT uses the installed app's sign-in: quit StatsDirect first. Its data
# folder is put back as it was. A live run also requires STATSDIRECT_LIVE_OPT_IN equal to the provider argument.
set -euo pipefail
# Building a test app is offline. A live check requires consent to spend this specific provider's allowance.
case "${1:-}" in
  build|forget-claude|forget-copilot) ;;
  chatgpt|copilot|claude)
    if [[ "${STATSDIRECT_LIVE_OPT_IN:-}" != "$1" ]]; then
      echo "No live questions sent. Set STATSDIRECT_LIVE_OPT_IN=$1 only to run this live check using your allowance." >&2
      exit 2
    fi ;;
  *) echo "Choose build, chatgpt, claude, copilot, forget-claude or forget-copilot." >&2; exit 2 ;;
esac
cd "$(dirname "$0")/.."
mkdir -p .build "$2"
OUT="$(cd "$2" && pwd)"; COPY="$OUT/StatsDirect Live AI Test.app"
if [[ "$1" == build ]]; then
  STATSDIRECT_TEST_KEEP_APP="$COPY" STATSDIRECT_AI_TEST_DRIVER=Tests/live-ai-driver.swift bash Scripts/test-script-ai.sh "${3:-$PWD/StatsDirect.app}"
  exit
fi
if [[ "$1" == chatgpt ]]; then
  DATA="$HOME/Library/Application Support/com.statsdirect.viewer.prototype"
  if pgrep -f 'com.statsdirect.viewer.prototype/TutorRuntime/' > /dev/null; then echo "FAIL: quit StatsDirect first"; exit 1; fi
  STATSDIRECT_LIVE_CHATGPT="$(find "$DATA/TutorRuntime" -path '*/bin/codex-app-server' -type f | sort -V | tail -1)"
  export STATSDIRECT_LIVE_CHATGPT STATSDIRECT_LIVE_CHATGPT_STORAGE="$DATA/ChatGPT Tutor"
  SAVED="$(mktemp -d)"; cp -cRp "$DATA/ChatGPT Tutor" "$SAVED/"
  if [[ -d "$DATA/AI Connection" ]]; then cp -cRp "$DATA/AI Connection" "$SAVED/"; fi
  restore() {
    rsync -a --delete "$SAVED/ChatGPT Tutor/" "$DATA/ChatGPT Tutor/"
    rm -rf "$DATA/AI Connection"
    if [[ -d "$SAVED/AI Connection" ]]; then cp -cRp "$SAVED/AI Connection" "$DATA/"; fi
    rm -rf "$SAVED"
  }
  trap restore EXIT
fi
if [[ "$1" == forget-* ]]; then export STATSDIRECT_LIVE_FORGET=1; fi
export STATSDIRECT_LIVE_PROVIDER="${1#forget-}" STATSDIRECT_LIVE_RESULTS="$OUT"
"$COPY/Contents/MacOS/$(/usr/libexec/PlistBuddy -c 'Print :CFBundleExecutable' "$COPY/Contents/Info.plist")" -NSApplicationCrashOnExceptions YES --run-tests
