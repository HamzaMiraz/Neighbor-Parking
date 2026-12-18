# Angular dev server on http://localhost:4200 with live reload; proxies /api and /hubs to the API on :5080.
. "$PSScriptRoot\env.ps1"
Push-Location (Join-Path $env:NP_ROOT 'src\client')
try {
  if (-not (Test-Path node_modules)) { npm ci }
  npx ng serve @args
} finally { Pop-Location }
