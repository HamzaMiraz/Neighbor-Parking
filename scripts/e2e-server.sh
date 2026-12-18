#!/usr/bin/env bash
# Starts the already-built API on http://localhost:5090 against the throwaway neighborparking_e2e database
# (migrated and seeded with demo data on startup). Used by scripts/e2e.sh.
set -euo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/env.sh"
export ASPNETCORE_ENVIRONMENT=Development
export ConnectionStrings__Default="Host=localhost;Port=${POSTGRES_PORT:-5434};Database=neighborparking_e2e;Username=${POSTGRES_USER:-neighborparking};Password=${POSTGRES_PASSWORD:-neighborparking_dev}"
export App__AllowedOrigins__0=http://localhost:5090
export RateLimits__AuthPerMinute=1000 RateLimits__SearchPerMinute=1000
cd "$NP_ROOT/src/NeighborParking.Api"
exec dotnet bin/Debug/net10.0/NeighborParking.Api.dll --urls http://localhost:5090
