#!/bin/bash
# Offline only. The program is the stand-in even on a Mac with Google's Antigravity CLI installed, Google's servers for its
# set-up are a stand-in in the driver itself, the sign-in is kept in a file of this run and never in the Keychain, and no
# browser opens. The run's folder is outside the repository: the client refuses to work under a development project.
# STATSDIRECT_ANTIGRAVITY_SAVED=<folder> adds the set-up of Google's real program from a copy downloaded before (list.json and
# payload.tar.gz), still without the network. Only ANTIGRAVITY_DOWNLOAD_APPROVED=1 downloads it from Google (about 110 MB).
set -euo pipefail
cd "$(dirname "$0")/.."
umask 077
mkdir -p .build
scratch="$(cd "$(mktemp -d "${TMPDIR:-/tmp}/statsdirect-gemini-check.XXXXXX")" && pwd -P)"
trap 'rm -rf "${scratch:?}"' EXIT
swiftc -warnings-as-errors -target arm64-apple-macosx14.0 -module-cache-path .build/swift-cache \
  Sources/{TutorRuntime,TutorRuntimeInstaller,AIConnection,AIProviderPolicy,ChatGPTTutor,ApprovedAIContext,GeminiClient,HelpClosestPage,AntigravityInstallation}.swift \
  Tests/gemini-driver.swift Tests/antigravity-stand-in.swift Tests/antigravity-install-checks.swift -o "$scratch/driver"
STATSDIRECT_GEMINI_SENTINEL=not-for-agent "$scratch/driver" "$PWD/Tests/gemini-fake.py" "$scratch"
