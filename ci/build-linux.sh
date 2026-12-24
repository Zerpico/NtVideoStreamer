#!/usr/bin/env bash
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$repo_root"

rid="linux-x64"
publish_root="$repo_root/publish"
web_output="$publish_root/frontend-dist"
app_output="$publish_root/NtStreamer-$rid"
temp_build_dir="$repo_root/.tmpbuild"

if ! dotnet workload list 2>/dev/null | grep -qi 'wasm-tools'; then
    echo "[ERROR] The wasm-tools workload is required. Install it with: dotnet workload install wasm-tools" >&2
    exit 1
fi

version="$(sed -n 's/.*<Version>\([^<]*\)<\/Version>.*/\1/p' src/NtStreamer.App/App.csproj | head -n 1)"
if [[ -z "$version" ]]; then
    echo "[ERROR] Could not read the app version from src/NtStreamer.App/App.csproj" >&2
    exit 1
fi

mkdir -p "$temp_build_dir"
export TMPDIR="$temp_build_dir"
export TMP="$temp_build_dir"
export TEMP="$temp_build_dir"

echo "[1/3] Publishing standalone WebAssembly client"
rm -rf "$web_output"
dotnet publish frontend/NtStreamer.Client.Web/Client.Web.csproj \
    --configuration Release \
    --output "$web_output" \
    -p:RunAOTCompilation=true \
    -p:InvariantGlobalization=true \
    -p:BlazorEnableTimeZoneSupport=false

echo "[2/3] Publishing self-contained trimmed backend ($rid)"
rm -rf "$app_output"
dotnet publish src/NtStreamer.App/App.csproj \
    --configuration Release \
    --runtime "$rid" \
    --self-contained true \
    --output "$app_output" \
    -p:SelfContained=true \
    -p:PublishTrimmed=true \
    -p:TrimMode=partial \
    -p:DebugType=None \
    -p:DebugSymbols=false \
    -p:PublishSingleFile=true \
    -p:PublishAot=false

# minimal size dotnet publish .\src\NtStreamer.App\App.csproj -c Release -r win-x64 -p:PublishAot=true -p:TrimMode=full -p:OptimizationPreference=Size -p:StackTraceSupport=false -o aot-win-x64   

echo "[3/3] Merging WebAssembly wwwroot into backend output"
rm -rf "$app_output/wwwroot"
mkdir -p "$app_output/wwwroot"
cp -a "$web_output/wwwroot/." "$app_output/wwwroot/"
cp "$web_output"/*.staticwebassets.endpoints.json "$app_output/"

echo "Building Debian package"
bash ci/package-linux.sh "$version"

echo "Done: $app_output and $publish_root/installers/NtStreamer_${version}_amd64.deb"
