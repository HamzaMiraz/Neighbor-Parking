# Source this file (bash) to keep every tool cache inside the project folder.
NP_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
export NP_ROOT
export DOTNET_CLI_HOME="$NP_ROOT/.tools/dotnet-home"
export NUGET_PACKAGES="$NP_ROOT/.tools/nuget/packages"
export NUGET_HTTP_CACHE_PATH="$NP_ROOT/.tools/nuget/http-cache"
export NUGET_PLUGINS_CACHE_PATH="$NP_ROOT/.tools/nuget/plugins-cache"
export DOTNET_CLI_TELEMETRY_OPTOUT=1
export DOTNET_NOLOGO=1
export DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1
export npm_config_cache="$NP_ROOT/.tools/npm-cache"
export npm_config_update_notifier=false
export NG_CLI_ANALYTICS=false
export TESTCONTAINERS_RYUK_DISABLED=false
