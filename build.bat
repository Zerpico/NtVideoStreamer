@echo off
setlocal
cd /d "%~dp0"

REM ============================================================
REM  NtVideoStreamer build script (Windows)
REM  Usage: build.bat [RID]     (default RID: win-x64)
REM  Output: publish\NtStreamer-<RID>\  - self-contained exe + wwwroot
REM ============================================================

set "RID=%~1"
if "%RID%"=="" set "RID=win-x64"

set "OUT_DIR=publish\NtStreamer-%RID%"
set "FRONT_DIR=publish\frontend-dist"

dotnet workload list | findstr /I "wasm-tools" >nul 2>&1
if errorlevel 1 (
    echo [ERROR] Workload 'wasm-tools' is required for AOT frontend build:
    echo         dotnet workload install wasm-tools
    exit /b 1
)

echo [1/3] Backend  -^> %OUT_DIR%
dotnet publish src\NtStreamer.App\App.csproj -c Release -r %RID% --sc -o "%OUT_DIR%" ^
    -p:PublishSingleFile=true -p:PublishTrimmed=true -p:DebugType=None
if errorlevel 1 (echo [ERROR] Backend publish failed & exit /b 1)

echo [2/3] Frontend (AOT, no .gz/.br) -^> %FRONT_DIR%
if exist "%FRONT_DIR%" rmdir /s /q "%FRONT_DIR%"
dotnet publish frontend\Frontend.Web\Frontend.Web.csproj -c Release -o "%FRONT_DIR%" ^
    -p:RunAOTCompilation=true -p:CompressionEnabled=false
if errorlevel 1 (echo [ERROR] Frontend publish failed & exit /b 1)

echo [3/3] Merging frontend wwwroot into backend output
if exist "%OUT_DIR%\wwwroot" rmdir /s /q "%OUT_DIR%\wwwroot"
if exist "%FRONT_DIR%\wwwroot" (set "WEB_SRC=%FRONT_DIR%\wwwroot") else (set "WEB_SRC=%FRONT_DIR%")
robocopy "%WEB_SRC%" "%OUT_DIR%\wwwroot" /E /NJH /NJS /NDL /NFL >nul
if errorlevel 8 (echo [ERROR] wwwroot copy failed & exit /b 1)

for /f %%S in ('powershell -NoProfile -Command "$s=(Get-ChildItem -LiteralPath '%OUT_DIR%' -Recurse -File | Measure-Object Length -Sum).Sum; [math]::Round($s/1MB,1)"') do set "SIZE=%%S"
echo.
echo Done: %OUT_DIR%  (%SIZE% MB)
endlocal
