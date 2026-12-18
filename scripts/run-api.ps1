# Runs the API in Development on http://localhost:5080 (expects `docker compose up -d db`).
. "$PSScriptRoot\env.ps1"
$env:ASPNETCORE_ENVIRONMENT = 'Development'
Push-Location (Join-Path $env:NP_ROOT 'src\NeighborParking.Api')
try { dotnet run --no-launch-profile --urls http://localhost:5080 @args } finally { Pop-Location }
