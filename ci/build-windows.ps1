[CmdletBinding()]
param(
    [string]$FrontendDir,
    [string]$Version,
    [switch]$PublishOnly
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$repoRoot = Split-Path -Parent $PSScriptRoot
Set-Location $repoRoot

$publishRoot = Join-Path $repoRoot 'publish'
$webOutput = Join-Path $publishRoot 'frontend-dist'
$appOutput = Join-Path $publishRoot 'NtStreamer-win-x64'
$installerOutput = Join-Path $publishRoot 'installers'
$appProject = Join-Path $repoRoot 'src/NtStreamer.App/App.csproj'
$versionProps = Join-Path $repoRoot 'Directory.Build.props'

if ([string]::IsNullOrWhiteSpace($Version)) {
    $versionPropsXml = [xml](Get-Content $versionProps -Raw)
    $versionNode = $versionPropsXml.SelectSingleNode('/Project/PropertyGroup/Version')
    if ($null -eq $versionNode) {
        throw "Could not read the app version from $versionProps"
    }
    $Version = $versionNode.InnerText.Trim()
}
$resolvedVersion = $Version.Trim()
if ([string]::IsNullOrWhiteSpace($resolvedVersion)) {
    throw 'Application version is empty'
}

$usePrebuiltFrontend = -not [string]::IsNullOrWhiteSpace($FrontendDir)
if ($usePrebuiltFrontend) {
    $webOutput = (Resolve-Path -LiteralPath $FrontendDir).Path
    if (-not (Test-Path -LiteralPath (Join-Path $webOutput 'wwwroot') -PathType Container)) {
        throw "Prebuilt frontend is missing wwwroot: $webOutput"
    }
    if (-not (Get-ChildItem -LiteralPath $webOutput -Filter '*.staticwebassets.endpoints.json' -File)) {
        throw "Prebuilt frontend is missing *.staticwebassets.endpoints.json: $webOutput"
    }
}

function Invoke-Dotnet([string[]]$Arguments) {
    & dotnet @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet $($Arguments -join ' ') failed with exit code $LASTEXITCODE"
    }
}

if (-not $usePrebuiltFrontend) {
    if (-not ((dotnet workload list 2>$null) -match 'wasm-tools')) {
        throw "The wasm-tools workload is required. Install it with: dotnet workload install wasm-tools"
    }

    Write-Host '[1/3] Publishing standalone WebAssembly client'
    if (Test-Path $webOutput) { Remove-Item $webOutput -Recurse -Force }
    $tempBuildDirectory = Join-Path $repoRoot '.tmpbuild'
    New-Item -ItemType Directory -Path $tempBuildDirectory -Force | Out-Null
    $originalTemp = $env:TEMP
    $originalTmp = $env:TMP
    $originalTmpDir = $env:TMPDIR
    try {
        $env:TEMP = $tempBuildDirectory
        $env:TMP = $tempBuildDirectory
        $env:TMPDIR = $tempBuildDirectory
        Invoke-Dotnet @(
            'publish', (Join-Path $repoRoot 'frontend/NtStreamer.Client.Web/Client.Web.csproj'),
            '--configuration', 'Release',
            '--output', $webOutput,
            '-p:RunAOTCompilation=true',
            '-p:InvariantGlobalization=true',
            '-p:BlazorEnableTimeZoneSupport=false'
        )
    } finally {
        if ($null -eq $originalTemp) { Remove-Item Env:TEMP -ErrorAction SilentlyContinue } else { $env:TEMP = $originalTemp }
        if ($null -eq $originalTmp) { Remove-Item Env:TMP -ErrorAction SilentlyContinue } else { $env:TMP = $originalTmp }
        if ($null -eq $originalTmpDir) { Remove-Item Env:TMPDIR -ErrorAction SilentlyContinue } else { $env:TMPDIR = $originalTmpDir }
    }
} else {
    Write-Host "Using prebuilt frontend from $webOutput"
}

Write-Host '[2/3] Publishing self-contained trimmed backend (win-x64)'
if (Test-Path $appOutput) { Remove-Item $appOutput -Recurse -Force }
Invoke-Dotnet @(
    'publish', $appProject,
    '--configuration', 'Release',
    '--runtime', 'win-x64',
    '--self-contained', 'true',
    '--output', $appOutput,
    "-p:Version=$resolvedVersion",
    '-p:SelfContained=true',
    '-p:PublishTrimmed=true',
    '-p:TrimMode=partial',
    '-p:DebugType=None',
    '-p:DebugSymbols=false',
    '-p:PublishSingleFile=true',
    '-p:PublishAot=false'
)

Write-Host '[3/3] Merging WebAssembly wwwroot into backend output'
$wwwroot = Join-Path $appOutput 'wwwroot'
if (Test-Path $wwwroot) { Remove-Item $wwwroot -Recurse -Force }
New-Item -ItemType Directory -Path $wwwroot -Force | Out-Null
Copy-Item (Join-Path $webOutput 'wwwroot/*') $wwwroot -Recurse -Force
Copy-Item (Join-Path $webOutput '*.staticwebassets.endpoints.json') $appOutput -Force

if (-not $PublishOnly) {
    Write-Host 'Building WiX MSI'
    New-Item -ItemType Directory -Path $installerOutput -Force | Out-Null
    & (Join-Path $PSScriptRoot 'windows/Generate-LicenseRtf.ps1') -Source (Join-Path $repoRoot 'LICENSE') -Output (Join-Path $PSScriptRoot 'windows/obj/License.rtf')
    $wixProject = Join-Path $PSScriptRoot 'windows/NtStreamer.Msi.wixproj'
    $generatedWxs = Join-Path $PSScriptRoot 'windows/obj/GeneratedApplicationFiles.wxs'
    & (Join-Path $PSScriptRoot 'windows/Generate-ApplicationFiles.ps1') -PublishDirectory $appOutput -OutputPath $generatedWxs
    Invoke-Dotnet @(
        'build', $wixProject,
        '--configuration', 'Release',
        "-p:AppPublishDir=$appOutput",
        "-p:AppVersion=$resolvedVersion"
    )
    $msiSource = Join-Path $PSScriptRoot 'windows/bin/Release/NtStreamer.msi'
    $msiTarget = Join-Path $installerOutput "NtStreamer-$resolvedVersion-win-x64.msi"
    if (-not (Test-Path $msiSource)) {
        throw "WiX build succeeded but MSI was not found at $msiSource"
    }
    Copy-Item $msiSource $msiTarget -Force
    Write-Host "Created $msiTarget"
}

Write-Host "Published $appOutput"
