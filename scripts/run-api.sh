#!/usr/bin/env bash
# Runs the API in Development on http://localhost:5080 (expects `docker compose up -d db`).
source "$(dirname "${BASH_SOURCE[0]}")/env.sh"
export ASPNETCORE_ENVIRONMENT=Development
cd "$NP_ROOT/src/NeighborParking.Api" && exec dotnet run --no-launch-profile --urls http://localhost:5080 "$@"
