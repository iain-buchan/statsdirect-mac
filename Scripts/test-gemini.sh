#!/bin/bash
# Offline only. The executable is the synthetic subprocess fixture even on a machine with agy installed.
set -euo pipefail
cd "$(dirname "$0")/.."
umask 077
mkdir -p .build
scratch="$(mktemp -d "$PWD/.build/gemini.XXXXXX")"
trap 'rm -rf "$scratch"' EXIT
swiftc -warnings-as-errors -target arm64-apple-macosx14.0 -module-cache-path .build/swift-cache \
  Sources/{TutorRuntime,TutorRuntimeInstaller,AIConnection,AIProviderPolicy,ChatGPTTutor,ApprovedAIContext,GeminiClient}.swift \
  Tests/gemini-driver.swift -o "$scratch/driver"
STATSDIRECT_GEMINI_SENTINEL=not-for-agent "$scratch/driver" "$PWD/Tests/gemini-fake.py" "$scratch"
