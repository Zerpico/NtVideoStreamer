[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Source,
    [Parameter(Mandatory)][string]$Output
)

$ErrorActionPreference = 'Stop'

$text = Get-Content -Raw -LiteralPath $Source
$text = $text -replace "`r`n", "`n" -replace "`r", "`n"
$escaped = $text.Replace('\', '\\').Replace('{', '\{').Replace('}', '\}')
$escaped = $escaped.Replace("`n", "\par`n")

$rtf = "{\rtf1\ansi\deff0{\fonttbl{\f0\fcharset0 Consolas;}}\f0\fs18 $escaped}"

$outputDirectory = Split-Path -Parent $Output
New-Item -ItemType Directory -Path $outputDirectory -Force | Out-Null
[System.IO.File]::WriteAllText($Output, $rtf, [System.Text.Encoding]::ASCII)
