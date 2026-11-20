<#
.SYNOPSIS
    Собирает Frontend.Android в APK.
.EXAMPLE
    .\build-android.ps1
    .\build-android.ps1 -Configuration Release -OutputDir .\dist
    .\build-android.ps1 -Release -Keystore .\ntstreamer.keystore -KeyAlias ntstreamer
#>
[CmdletBinding()]
param(
    # Путь к проекту Android относительно текущей папки.
    [string]$ProjectPath = "frontend\NtStreamer.Client.Android\NtStreamer.Client.Android.csproj",

    # Debug или Release.
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release",

    # Куда положить готовый APK.
    [string]$OutputDir = ".\dist",

    # Release-подпись. Без ключа Release собирается отладочным ключом (годится только для тестов).
    [switch]$Release,
    [string]$Keystore,
    [string]$KeyAlias = "ntstreamer",
    [string]$StorePass,
    [string]$KeyPass,

    # AOT ускоряет приложение, но сильно удлиняет сборку.
    [switch]$Aot,

    # Оставить промежуточные файлы в bin/obj.
    [switch]$KeepIntermediate
)

$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest

function Write-Step([string]$Text) {
    Write-Host "`n==> $Text" -ForegroundColor Cyan
}

# --- Проверки окружения ---------------------------------------------------
Write-Step "Проверка окружения"

$dotnet = Get-Command dotnet -ErrorAction SilentlyContinue
if (-not $dotnet) { throw "dotnet не найден в PATH." }

$project = (Resolve-Path -LiteralPath $ProjectPath -ErrorAction SilentlyContinue)
if (-not $project) { throw "Проект не найден: $ProjectPath" }
$project = $project.Path

$workloads = (& dotnet workload list) -join "`n"
if ($workloads -notmatch "android") {
    throw "Не установлена рабочая нагрузка android. Выполните: dotnet workload install android"
}

if (-not (Get-Command keytool -ErrorAction SilentlyContinue) -and ($Release -or $Keystore)) {
    Write-Warning "keytool не найден в PATH. Сборка без своего ключа может не пройти."
}

Write-Host "Проект:        $project"
Write-Host "Конфигурация:  $Configuration"

# --- Свой ключ подписи ----------------------------------------------------
$signing = @()
if ($Keystore) {
    Write-Step "Подпись своим ключом"

    if (-not (Test-Path -LiteralPath $Keystore)) {
        throw "Ключ не найден: $Keystore. Создайте его командой: keytool -genkeypair -v -keystore $Keystore -alias $KeyAlias -keyalg RSA -keysize 2048 -validity 10000 -storepass <пароль> -keypass <пароль> -dname `"CN=NtStreamer`""
    }
    if (-not $StorePass) { throw "Укажите -StorePass для ключа $Keystore." }
    if (-not $KeyPass) { $KeyPass = $StorePass }   # PKCS12 обычно требует одинаковые пароли

    $keystoreFull = (Resolve-Path -LiteralPath $Keystore).Path
    $signing = @(
        "-p:AndroidKeyStore=true",
        "-p:AndroidSigningKeyStore=$keystoreFull",
        "-p:AndroidSigningStorePass=$StorePass",
        "-p:AndroidSigningKeyAlias=$KeyAlias",
        "-p:AndroidSigningKeyPass=$KeyPass"
    )
}
elseif ($Release) {
    Write-Warning "Ключ не указан: APK будет подписан отладочным ключом и не подойдёт для публикации."
}

# --- Сборка ---------------------------------------------------------------
Write-Step "Сборка APK"

$publishArgs = @(
    "publish", $project,
    "-f", "net10.0-android",
    "-c", $Configuration,
    "-p:AndroidPackageFormat=apk",      # именно APK, а не AAB
    "-p:AndroidEnableProfiledAot=false"
)
if ($Aot) { $publishArgs += "-p:RunAOTCompilation=true" }
if (-not $KeepIntermediate) { $publishArgs += "--nologo" }
$publishArgs += $signing

& dotnet @publishArgs
if ($LASTEXITCODE -ne 0) { throw "Сборка завершилась с ошибкой (код $LASTEXITCODE)." }

# --- Результат ------------------------------------------------------------
Write-Step "Поиск готового APK"

$publishDir = Join-Path (Split-Path $project) "bin\$Configuration\net10.0-android\publish"
if (-not (Test-Path -LiteralPath $publishDir)) {
    throw "Папка публикации не найдена: $publishDir"
}

$apk = Get-ChildItem -LiteralPath $publishDir -Filter "*.apk" -Recurse |
       Where-Object { $_.Name -like "*-Signed.apk" } |
       Sort-Object LastWriteTime -Descending |
       Select-Object -First 1

if (-not $apk) {
    $apk = Get-ChildItem -LiteralPath $publishDir -Filter "*.apk" -Recurse |
           Sort-Object LastWriteTime -Descending |
           Select-Object -First 1
}
if (-not $apk) { throw "APK не найден в $publishDir" }

New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null
$target = Join-Path (Resolve-Path $OutputDir) $apk.Name
Copy-Item -LiteralPath $apk.FullName -Destination $target -Force

$sizeMb = [Math]::Round($apk.Length / 1MB, 1)
Write-Host "`nГотово." -ForegroundColor Green
Write-Host "APK:  $target"
Write-Host "Размер: $sizeMb МБ"
Write-Host "Установка на подключённое устройство: adb install -r `"$target`""