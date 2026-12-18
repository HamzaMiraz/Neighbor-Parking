# Dot-source this file (. .\scripts\env.ps1) to keep every tool cache inside the project folder.
$NpRoot = Split-Path -Parent $PSScriptRoot
$env:NP_ROOT = $NpRoot
$env:DOTNET_CLI_HOME = Join-Path $NpRoot '.tools\dotnet-home'
$env:NUGET_PACKAGES = Join-Path $NpRoot '.tools\nuget\packages'
$env:NUGET_HTTP_CACHE_PATH = Join-Path $NpRoot '.tools\nuget\http-cache'
$env:NUGET_PLUGINS_CACHE_PATH = Join-Path $NpRoot '.tools\nuget\plugins-cache'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
$env:npm_config_cache = Join-Path $NpRoot '.tools\npm-cache'
$env:npm_config_update_notifier = 'false'
$env:NG_CLI_ANALYTICS = 'false'
