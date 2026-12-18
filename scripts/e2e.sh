#!/usr/bin/env bash
# Full browser walkthrough against a throwaway database (neighborparking_e2e) on http://localhost:5090.
# Your development database is not touched. Requires Docker and an installed Chrome (or CHROME_PATH).
# Usage: bash scripts/e2e.sh [screenshotDir]
set -euo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/env.sh"
cd "$NP_ROOT"
PGUSER_="${POSTGRES_USER:-neighborparking}"; PGPASS_="${POSTGRES_PASSWORD:-neighborparking_dev}"; PGPORT_="${POSTGRES_PORT:-5434}"
SHOTS="${1:-$NP_ROOT/.tools/e2e-shots}"; mkdir -p "$SHOTS"

docker compose up -d db >/dev/null
until docker compose exec -T db pg_isready -U "$PGUSER_" >/dev/null 2>&1; do sleep 1; done
docker compose exec -T db psql -q -U "$PGUSER_" -d postgres -c "DROP DATABASE IF EXISTS neighborparking_e2e WITH (FORCE)"

bash scripts/build-client.sh >/dev/null
dotnet build src/NeighborParking.Api -nologo -v q

bash scripts/e2e-server.sh > .tools/e2e-api.log 2>&1 &
API_PID=$!
trap 'kill $API_PID 2>/dev/null; pkill -f "urls http://localhost:5090" 2>/dev/null || true' EXIT
for _ in $(seq 1 60); do curl -sf http://localhost:5090/health/ready >/dev/null && break; sleep 1; done

cd tests/e2e
[ -d node_modules ] || npm ci --no-audit --no-fund
node full.mjs http://localhost:5090 "$SHOTS"
