#!/usr/bin/env bash
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$repo_root"

version="${1:-$(sed -n 's/.*<Version>\([^<]*\)<\/Version>.*/\1/p' src/NtStreamer.App/App.csproj | head -n 1)}"
app_output="$repo_root/publish/NtStreamer-linux-x64"
package_root="$repo_root/publish/deb-root"
installers="$repo_root/publish/installers"

if [[ -z "$version" ]]; then
    echo "[ERROR] Package version is required" >&2
    exit 1
fi
if [[ ! -x "$app_output/NtStreamer.App" ]]; then
    echo "[ERROR] Linux publish not found: $app_output. Run ci/build-linux.sh first." >&2
    exit 1
fi
if ! command -v dpkg-deb >/dev/null 2>&1; then
    echo "[ERROR] dpkg-deb is required to build the Debian package" >&2
    exit 1
fi

rm -rf "$package_root"
mkdir -p \
    "$package_root/DEBIAN" \
    "$package_root/opt/ntstreamer" \
    "$package_root/usr/share/ntstreamer" \
    "$package_root/lib/systemd/system" \
    "$installers"
cp -a "$app_output/." "$package_root/opt/ntstreamer/"
install -m 0644 ci/linux/server_config.default.json \
    "$package_root/usr/share/ntstreamer/server_config.default.json"
install -m 0644 ci/linux/ntstreamer.service \
    "$package_root/lib/systemd/system/ntstreamer.service"
install -m 0644 ci/linux/control "$package_root/DEBIAN/control"
sed -i "s/@VERSION@/$version/g" "$package_root/DEBIAN/control"
install -m 0755 ci/linux/postinst "$package_root/DEBIAN/postinst"
install -m 0755 ci/linux/prerm "$package_root/DEBIAN/prerm"
install -m 0755 ci/linux/postrm "$package_root/DEBIAN/postrm"

dpkg-deb --root-owner-group --build "$package_root" "$installers/NtStreamer_${version}_amd64.deb"
