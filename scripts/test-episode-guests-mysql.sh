#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."

exec dotnet test tests/cafedebug.backend.api.integration.test/cafedebug.backend.api.integration.test.csproj \
    --configuration Release "$@"
