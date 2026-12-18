#!/usr/bin/env bash
# Backend tests (unit + integration against a throwaway PostgreSQL container; Docker must be running).
set -euo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/env.sh"
cd "$NP_ROOT" && dotnet test --project tests/NeighborParking.Tests "$@"
