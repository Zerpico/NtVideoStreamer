# CI builds and installers

The platform build scripts publish the standalone Blazor WebAssembly client
with AOT, publish the self-contained trimmed backend for that platform, and
merge the client's `wwwroot` into the backend output.

## Build on Linux

```sh
dotnet workload install wasm-tools
bash ci/build-linux.sh
```

This creates `publish/NtStreamer-linux-x64/` and
`publish/installers/NtStreamer_<version>_amd64.deb`. The Debian package installs
the application in `/opt/ntstreamer`, the service config in
`/etc/ntstreamer/server_config.json`, and persistent default media storage in
`/var/lib/ntstreamer/media`. Its `postinst` moves an existing config from
`LOCALAPPDATA`, XDG LocalApplicationData paths, or a home directory only when
the package config does not already exist.

## Build on Windows

```powershell
dotnet workload install wasm-tools
./ci/build-windows.ps1
```

WiX Toolset 5.0.2 is restored from NuGet by the MSI project. This creates
`publish/NtStreamer-win-x64/` and
`publish/installers/NtStreamer-<version>-win-x64.msi`. The MSI installs and
starts the native `NtStreamer` Windows service; its command line uses
`run -c "%ProgramData%\NtStreamer\server_config.json"` and its initial config
stores media under `%ProgramData%\NtStreamer\media`.

### Windows installer UI

The MSI uses the standard `WixUI_Minimal` set: a Russian welcome + license
screen, then progress, then finish. The license is generated from the repository
`LICENSE` into RTF by `ci/windows/Generate-LicenseRtf.ps1`; `ci/build-windows.ps1`
runs it before building the MSI. Double-click starts the UI; `msiexec /i <msi>
/qn` performs a silent install. Maintenance, cancel, repair and verify dialogs
are the stock WixUI ones, so there is no custom dialog code.

Branding images live in `resources/`:

- `dialog.png` (493×312) — dialog background for welcome/license, maintenance
  and finish. It has a narrow dark brand strip on the left and a light right
  side for black text.
- `banner.png` (493×58) — top banner for progress, maintenance-type, verify and
  the stock error/prepare dialogs. It has a light background with the logo on
  the right and space for the black title on the left.

Both must stay regular 24-bit RGB PNGs with exactly those dimensions; the test
script checks the format and dimensions. The dark full-screen originals are kept
as `dialog-dark.png`/`banner-dark.png` but are not used by the installer. If you
replace the artwork, keep the right side of `dialog.png` light and the left side
of `banner.png` clear for the black text.

Service install, `server_config.json` migration and upgrade behavior are
unchanged; see the port note below.

The Windows installer treats `%ProgramData%\NtStreamer\server_config.json` as a
permanent, never-overwritten component: it is created from the template only
when missing, and an existing configuration is kept across install, repair and
upgrade. Delete the file manually to regenerate the default.

The root `build.sh` and `build.bat` are convenience wrappers for these canonical
scripts. Both backend publishes use `SelfContained=true`, partial trimming,
`DebugType=None`, `DebugSymbols=false`, `PublishSingleFile=true`, and
`PublishAot=false`. Native backend libraries are bundled and extracted at startup.
WebAssembly AOT is enabled separately with `RunAOTCompilation=true`; invariant
globalization and disabled time-zone data reduce the client payload. Culture-based
date/number formatting becomes invariant, and local-time conversion may fall back to UTC.
The scripts point temporary build files at the ignored repository `.tmpbuild/` directory
to avoid Unicode user-temp paths in the AOT toolchain.

Changing the server ports asks the backend to exit cleanly. systemd is configured
with `Restart=always`; the native Windows service will remain stopped after this
clean exit and must be started again manually. Windows service recovery is only
for failures.

The Debian migration moves only the configuration file. If an old configuration
uses a relative media path, existing media files are not migrated automatically;
review `Storage.RootPath` and move those files separately if needed.
