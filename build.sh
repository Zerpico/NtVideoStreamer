#!/usr/bin/env bash
# ============================================================
#  NtVideoStreamer build script (Linux)
#  Usage: ./build.sh [RID]     (default RID: linux-x64)
#  Output: publish/NtStreamer-<RID>/  - self-contained exe + wwwroot
# ============================================================
set -euo pipefail
cd "$(dirname "$0")"

RID="${1:-linux-x64}"
OUT_DIR="publish/NtStreamer-${RID}"
FRONT_DIR="publish/frontend-dist"

if ! dotnet workload list 2>/dev/null | grep -qi "wasm-tools"; then
    echo "[ERROR] Workload 'wasm-tools' is required for AOT frontend build:"
    echo "        dotnet workload install wasm-tools"
    exit 1
fi

echo "[1/3] Backend  -> ${OUT_DIR}"
dotnet publish src/NtStreamer.App/App.csproj -c Release -r "${RID}" --sc -o "${OUT_DIR}" \
    -p:PublishSingleFile=true -p:PublishTrimmed=true -p:DebugType=None

echo "[2/3] Frontend (AOT, no .gz/.br) -> ${FRONT_DIR}"
rm -rf "${FRONT_DIR}"
dotnet publish frontend/Frontend.Web/Frontend.Web.csproj -c Release -o "${FRONT_DIR}" \
    -p:RunAOTCompilation=true -p:CompressionEnabled=false

echo "[3/3] Merging frontend wwwroot into backend output"
rm -rf "${OUT_DIR}/wwwroot"
if [ -d "${FRONT_DIR}/wwwroot" ]; then
    WEB_SRC="${FRONT_DIR}/wwwroot"
else
    WEB_SRC="${FRONT_DIR}"
fi
cp -a "${WEB_SRC}" "${OUT_DIR}/wwwroot"

echo
echo "Done: ${OUT_DIR}  ($(du -sh "${OUT_DIR}" | cut -f1))"
