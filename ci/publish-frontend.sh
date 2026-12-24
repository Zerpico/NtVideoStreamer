#!/usr/bin/env bash
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$repo_root"

output_dir="${1:-$repo_root/publish/frontend-dist}"

if ! dotnet workload list 2>/dev/null | grep -qi 'wasm-tools'; then
    echo "[ERROR] The wasm-tools workload is required. Install it with: dotnet workload install wasm-tools" >&2
    exit 1
fi

rm -rf "$output_dir"
mkdir -p "$output_dir"

echo "Publishing standalone WebAssembly client to $output_dir"
dotnet publish frontend/NtStreamer.Client.Web/Client.Web.csproj \
    --configuration Release \
    --output "$output_dir" \
    -p:RunAOTCompilation=true \
    -p:InvariantGlobalization=true \
    -p:BlazorEnableTimeZoneSupport=false

if [[ ! -d "$output_dir/wwwroot" ]] || ! compgen -G "$output_dir/*.staticwebassets.endpoints.json" >/dev/null; then
    echo "[ERROR] WebAssembly publish did not produce wwwroot and *.staticwebassets.endpoints.json" >&2
    exit 1
fi
