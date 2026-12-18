#!/usr/bin/env bash
# Angular dev server on http://localhost:4200 with live reload; proxies /api and /hubs to the API on :5080.
source "$(dirname "${BASH_SOURCE[0]}")/env.sh"
cd "$NP_ROOT/src/client" && { [ -d node_modules ] || npm ci; } && exec npx ng serve "$@"
