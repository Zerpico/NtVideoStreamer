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

WiX Toolset 4 is restored from NuGet by the MSI project. This creates
`publish/NtStreamer-win-x64/` and
`publish/installers/NtStreamer-<version>-win-x64.msi`. The MSI installs and
starts the native `NtStreamer` Windows service; its command line uses
`run -c "%ProgramData%\NtStreamer\server_config.json"` and its initial config
stores media under `%ProgramData%\NtStreamer\media`.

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
