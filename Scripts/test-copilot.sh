#!/bin/bash
# Isolated app bundle, synthetic Entra + Work IQ and an ephemeral localhost callback.
set -euo pipefail
cd "$(dirname "$0")/.."
mkdir -p .build
STATSDIRECT_AI_TEST_DRIVER=Tests/copilot-driver.swift bash Scripts/test-script-ai.sh "${1:-$PWD/StatsDirect.app}"
