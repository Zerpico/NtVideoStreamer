[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$PublishDirectory,

    [Parameter(Mandatory)]
    [string]$OutputPath
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$publishRoot = (Resolve-Path -LiteralPath $PublishDirectory).Path
$files = Get-ChildItem -LiteralPath $publishRoot -File -Recurse |
    Where-Object { $_.Extension -ne '.pdb' -and $_.Name -ne 'NtStreamer.App.exe' }
if (-not $files) {
    throw "No application payload files found in $publishRoot"
}

function Get-IdSuffix([string]$Value) {
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        $bytes = $sha.ComputeHash([System.Text.Encoding]::UTF8.GetBytes($Value))
        return ([System.BitConverter]::ToString($bytes) -replace '-', '').Substring(0, 16)
    } finally {
        $sha.Dispose()
    }
}

$namespaceUri = 'http://wixtoolset.org/schemas/v4/wxs'
$document = New-Object System.Xml.XmlDocument
$declaration = $document.CreateXmlDeclaration('1.0', 'utf-8', $null)
$null = $document.AppendChild($declaration)
$wix = $document.CreateElement('Wix', $namespaceUri)
$null = $document.AppendChild($wix)
$fragment = $document.CreateElement('Fragment', $namespaceUri)
$null = $wix.AppendChild($fragment)
$directoryRef = $document.CreateElement('DirectoryRef', $namespaceUri)
$directoryRef.SetAttribute('Id', 'INSTALLFOLDER')
$null = $fragment.AppendChild($directoryRef)
$componentGroup = $document.CreateElement('ComponentGroup', $namespaceUri)
$componentGroup.SetAttribute('Id', 'ApplicationFiles')
$null = $fragment.AppendChild($componentGroup)

$directories = @{}
foreach ($file in $files) {
    $relativePath = $file.FullName.Substring($publishRoot.Length).TrimStart([char]'\', [char]'/')
    $segments = $relativePath -split '[\\/]'
    $parent = $directoryRef
    $currentRelativeDirectory = ''

    $directorySegments = if ($segments.Length -gt 1) { $segments[0..($segments.Length - 2)] } else { @() }
    foreach ($segment in $directorySegments) {
        $currentRelativeDirectory = if ($currentRelativeDirectory) {
            "$currentRelativeDirectory/$segment"
        } else {
            $segment
        }

        if (-not $directories.ContainsKey($currentRelativeDirectory)) {
            $directory = $document.CreateElement('Directory', $namespaceUri)
            $directory.SetAttribute('Id', "PayloadDir_$(Get-IdSuffix $currentRelativeDirectory)")
            $directory.SetAttribute('Name', $segment)
            $null = $parent.AppendChild($directory)
            $directories[$currentRelativeDirectory] = $directory
        }
        $parent = $directories[$currentRelativeDirectory]
    }

    $relativeFile = $relativePath -replace '[\\/]', '/'
    $componentId = "PayloadComponent_$(Get-IdSuffix $relativeFile)"
    $component = $document.CreateElement('Component', $namespaceUri)
    $component.SetAttribute('Id', $componentId)
    $component.SetAttribute('Guid', '*')
    $null = $parent.AppendChild($component)

    $installedFile = $document.CreateElement('File', $namespaceUri)
    $installedFile.SetAttribute('Id', "PayloadFile_$(Get-IdSuffix $relativeFile)")
    $installedFile.SetAttribute('Source', $file.FullName)
    $versionInfo = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($file.FullName)
    if ($versionInfo.FileVersion -or $versionInfo.ProductVersion) {
        $installedFile.SetAttribute('DefaultLanguage', '1033')
    }
    $installedFile.SetAttribute('KeyPath', 'yes')
    $null = $component.AppendChild($installedFile)

    $componentRef = $document.CreateElement('ComponentRef', $namespaceUri)
    $componentRef.SetAttribute('Id', $componentId)
    $null = $componentGroup.AppendChild($componentRef)
}

$outputDirectory = Split-Path -Parent $OutputPath
New-Item -ItemType Directory -Path $outputDirectory -Force | Out-Null
$settings = New-Object System.Xml.XmlWriterSettings
$settings.Indent = $true
$settings.Encoding = New-Object System.Text.UTF8Encoding($false)
$writer = [System.Xml.XmlWriter]::Create($OutputPath, $settings)
try {
    $document.Save($writer)
} finally {
    $writer.Dispose()
}
