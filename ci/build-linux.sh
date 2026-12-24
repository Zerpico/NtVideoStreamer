#!/usr/bin/env bash
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$repo_root"

frontend_dir=""
version=""

while [[ $# -gt 0 ]]; do
    case "$1" in
        --frontend-dir)
            if [[ $# -lt 2 ]]; then
                echo "[ERROR] --frontend-dir requires a value" >&2
                exit 2
            fi
            frontend_dir="$2"
            shift 2
            ;;
        --version)
            if [[ $# -lt 2 ]]; then
                echo "[ERROR] --version requires a value" >&2
                exit 2
            fi
            version="$2"
            shift 2
            ;;
        *)
            echo "Usage: $0 [--frontend-dir DIR] [--version VERSION]" >&2
            exit 2
            ;;
    esac
done

rid="linux-x64"
publish_root="$repo_root/publish"
web_output="$publish_root/frontend-dist"
app_output="$publish_root/NtStreamer-$rid"

if [[ -z "$version" ]]; then
    version="$(sed -n 's/.*<Version>\([^<]*\)<\/Version>.*/\1/p' src/NtStreamer.App/App.csproj | head -n 1 | tr -d '\r')"
fi
if [[ -z "$version" ]]; then
    echo "[ERROR] Could not read the app version from src/NtStreamer.App/App.csproj" >&2
    exit 1
fi

if [[ -n "$frontend_dir" ]]; then
    web_output="$(cd "$frontend_dir" && pwd)"
    if [[ ! -d "$web_output/wwwroot" ]]; then
        echo "[ERROR] Prebuilt frontend is missing wwwroot: $web_output" >&2
        exit 1
    fi
    if ! compgen -G "$web_output/*.staticwebassets.endpoints.json" >/dev/null; then
        echo "[ERROR] Prebuilt frontend is missing *.staticwebassets.endpoints.json: $web_output" >&2
        exit 1
    fi
    echo "Using prebuilt frontend from $web_output"
else
    echo "[1/3] Publishing standalone WebAssembly client"
    bash ci/publish-frontend.sh "$web_output"
fi

echo "[2/3] Publishing self-contained trimmed backend ($rid)"
rm -rf "$app_output"
dotnet publish src/NtStreamer.App/App.csproj \
    --configuration Release \
    --runtime "$rid" \
    --self-contained true \
    --output "$app_output" \
    "-p:Version=$version" \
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
