#!/bin/sh
# Builds the formula engine with the .NET SDK named in FORMULA_DOTNET, without the network.
# Usage: build.sh [project folder under FormulaEngine, default StatsDirect.Formulas] [extra dotnet build arguments]
# NumericsDir may name the folder of the StatsDirect numerics source when the engine is not checked out under FullEngine/Upstream.
set -eu
here="$(cd "$(dirname "$0")" && pwd)"
if [ -z "${FORMULA_DOTNET:-}" ] || [ -z "${FORMULA_HOME:-}" ]; then
  echo "Set FORMULA_DOTNET to the dotnet executable and FORMULA_HOME to a folder for the files the SDK keeps." >&2
  exit 64
fi
export DOTNET_CLI_HOME="$FORMULA_HOME/cli" NUGET_PACKAGES="$FORMULA_HOME/packages" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1
mkdir -p "$DOTNET_CLI_HOME" "$NUGET_PACKAGES"
project="${1:-StatsDirect.Formulas}"
[ $# -gt 0 ] && shift
exec "$FORMULA_DOTNET" build "$here/$project" -c Release --nologo -v q -clp:NoSummary "$@"
