# Backend tests (unit + integration against a throwaway PostgreSQL container; Docker must be running).
. "$PSScriptRoot\env.ps1"
Push-Location $env:NP_ROOT
try { dotnet test --project tests/NeighborParking.Tests @args } finally { Pop-Location }
