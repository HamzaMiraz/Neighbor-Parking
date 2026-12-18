#!/usr/bin/env bash
# Production build of the Angular client into src/NeighborParking.Api/wwwroot (served by the API).
set -euo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/env.sh"
cd "$NP_ROOT/src/client" && { [ -d node_modules ] || npm ci; } && npx ng build
