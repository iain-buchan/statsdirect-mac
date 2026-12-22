#!/bin/bash
# Use my AI: the connection's words, the recipient key and its secret, a saved sign-in across launches and an updated
# component, offline versus signed out, setup, and binding questions, streams and tool calls to the account shown.
# Synthetic accounts only (Tests/mock-use-my-ai-server.py); nothing signs in to a real service.
set -euo pipefail
cd "$(dirname "$0")/.."
mkdir -p .build
bash Scripts/test-gemini.sh
TEST_WORK="$(mktemp -d "$PWD/.build/use-my-ai.XXXXXX")"
trap 'rm -rf "$TEST_WORK"' EXIT
SOURCES=(Sources/TutorRuntime.swift Sources/TutorRuntimeInstaller.swift Sources/AIConnection.swift Sources/AIProviderPolicy.swift Sources/ChatGPTTutor.swift)
swiftc -warnings-as-errors -module-cache-path .build/swift-cache -target arm64-apple-macosx14.0 "${SOURCES[@]}" Tests/use-my-ai-protocol-driver.swift -o "$TEST_WORK/use-my-ai-test"
"$TEST_WORK/use-my-ai-test" "$PWD/Tests/mock-use-my-ai-server.py" "$TEST_WORK/work" "$PWD/Content/Tutor"
# The model choice and the allowance, below the panes: the words, the list and the saved choice, the reads and the failures.
swiftc -warnings-as-errors -module-cache-path .build/swift-cache -target arm64-apple-macosx14.0 "${SOURCES[@]}" Tests/ai-model-allowance-driver.swift -o "$TEST_WORK/ai-model-allowance-test"
"$TEST_WORK/ai-model-allowance-test" "$PWD/Tests/mock-use-my-ai-server.py" "$TEST_WORK/model-work" "$PWD/Content/Tutor"
# The app: menus, AI Options, the panes and Learning's host, with the same synthetic accounts. Pass the built app to copy;
# STATSDIRECT_USE_MY_AI_PROTOCOL_ONLY=1 stops after the checks above.
if [[ "${STATSDIRECT_USE_MY_AI_PROTOCOL_ONLY:-0}" != "1" ]]; then
  STATSDIRECT_AI_TEST_DRIVER=Tests/use-my-ai-app-driver.swift bash Scripts/test-script-ai.sh "${1:-$PWD/StatsDirect.app}"
  # The model choice and the allowance in the app: AI Options' two rows, the reply label, the early line and the failures.
  STATSDIRECT_AI_TEST_DRIVER=Tests/ai-model-allowance-app-driver.swift bash Scripts/test-script-ai.sh "${1:-$PWD/StatsDirect.app}"
  bash Scripts/test-copilot.sh "${1:-$PWD/StatsDirect.app}"
fi
