#requires -Version 7.0
<#
    Интеграционная проверка live MPEG-DASH через ffprobe/ffmpeg.

    Требования: ffmpeg/ffprobe в PATH, собранный src/NtStreamer.App.
    Пример:
        pwsh tests/integration/dash/check.ps1
        pwsh tests/integration/dash/check.ps1 -KeepRunning
#>
param(
    [string]$Exe = '',
    [string]$WorkDir = (Join-Path $env:TEMP 'ntstreamer-dash-it'),
    [int]$HttpPort = 18083,
    [int]$RtspPort = 18553,
    [int]$RtmpPort = 19353,
    [switch]$KeepRunning
)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..')).Path
if (-not $Exe) {
    $Exe = Join-Path $repo 'src\NtStreamer.App\bin\Debug\net10.0\win-x64\NtStreamer.App.exe'
}

$configSource = Join-Path $PSScriptRoot 'server_config.json'
$config = Join-Path $WorkDir 'server_config.json'
$mediaDir = Join-Path $WorkDir 'media'
$outDir = Join-Path $WorkDir 'out'
$log = Join-Path $WorkDir 'server.out.log'
$errLog = Join-Path $WorkDir 'server.err.log'
$pidFile = Join-Path $WorkDir 'server.pid'
$failures = [System.Collections.Generic.List[string]]::new()

function Pass([string]$name) { Write-Host "PASS  $name" -ForegroundColor Green }
function Fail([string]$name, [string]$message) {
    $script:failures.Add($name)
    Write-Host "FAIL  $name : $message" -ForegroundColor Red
}
function Check([string]$name, [scriptblock]$body) {
    try { & $body; Pass $name } catch { Fail $name $_.Exception.Message }
}
function Wait-Http([string]$url, [int]$timeoutSeconds = 30) {
    $deadline = (Get-Date).AddSeconds($timeoutSeconds)
    while ((Get-Date) -lt $deadline) {
        try {
            $response = Invoke-WebRequest $url -UseBasicParsing -TimeoutSec 15
            if ($response.StatusCode -eq 200) { return $response }
        } catch { Start-Sleep -Milliseconds 250 }
    }
    return $null
}
function Ensure-Media([string]$file, [string[]]$ffargs) {
    if (Test-Path $file) { return }
    Write-Host "Generating $([IO.Path]::GetFileName($file))..."
    & ffmpeg @ffargs
    if ($LASTEXITCODE -ne 0) { throw "failed to generate $file" }
}

if (-not (Test-Path $Exe)) { throw "Server executable not found: $Exe. Build the solution first." }
foreach ($tool in 'ffmpeg', 'ffprobe') {
    if (-not (Get-Command $tool -ErrorAction SilentlyContinue)) { throw "$tool not found in PATH" }
}

New-Item -ItemType Directory -Force $WorkDir, $mediaDir, $outDir | Out-Null
Copy-Item $configSource $config -Force

$source = @('-v', 'error', '-y',
    '-f', 'lavfi', '-i', 'testsrc2=size=640x360:rate=25',
    '-f', 'lavfi', '-i', 'sine=frequency=440:sample_rate=48000',
    '-t', '30')
Ensure-Media (Join-Path $mediaDir 'test.mp4') ($source + @(
    '-c:v', 'libx264', '-preset', 'veryfast', '-pix_fmt', 'yuv420p', '-g', '50',
    '-c:a', 'aac', '-b:a', '128k', '-shortest', (Join-Path $mediaDir 'test.mp4')))
Ensure-Media (Join-Path $mediaDir 'h265_aac.mkv') ($source + @(
    '-c:v', 'libx265', '-preset', 'ultrafast', '-pix_fmt', 'yuv420p', '-g', '50',
    '-c:a', 'aac', '-b:a', '128k', '-shortest', (Join-Path $mediaDir 'h265_aac.mkv')))

if (Test-Path $pidFile) {
    Stop-Process -Id ([int](Get-Content $pidFile)) -Force -ErrorAction SilentlyContinue
    Start-Sleep -Milliseconds 500
}
$server = Start-Process -FilePath $Exe -ArgumentList 'run', '-c', $config -WorkingDirectory $WorkDir `
    -RedirectStandardOutput $log -RedirectStandardError $errLog -PassThru
$server.Id | Set-Content $pidFile

try {
    if (-not (Wait-Http "http://127.0.0.1:$HttpPort/alive" 30)) {
        throw "HTTP port $HttpPort did not open; see $log"
    }

    Check 'playback содержит DASH-опцию' {
        $playback = (Invoke-WebRequest "http://127.0.0.1:$HttpPort/api/v1/channels/movie/playback" -UseBasicParsing).Content | ConvertFrom-Json
        $dash = $playback.options | Where-Object { $_.id -eq 'dash' }
        if (-not $dash) { throw 'dash option not found' }
        if ($dash.path -ne '/dash/movie/manifest.mpd') { throw "unexpected path: $($dash.path)" }
    }

    $manifestUrl = "http://127.0.0.1:$HttpPort/dash/movie/manifest.mpd"
    $manifest = Wait-Http $manifestUrl 20
    if (-not $manifest) { throw 'DASH manifest did not become ready' }
    $xml = [xml]$manifest.Content
    Check 'manifest.mpd: dynamic MPD с video+audio' {
        if ($xml.MPD.type -ne 'dynamic') { throw "type=$($xml.MPD.type)" }
        $sets = $xml.MPD.Period.AdaptationSet
        if (@($sets).Count -ne 2) { throw "adaptation sets=$(@($sets).Count)" }
        if (-not ($sets | Where-Object { $_.contentType -eq 'video' })) { throw 'no video set' }
        if (-not ($sets | Where-Object { $_.contentType -eq 'audio' })) { throw 'no audio set' }
    }

    Check 'ffprobe DASH movie: h264 + aac' {
        $json = & ffprobe -v error -show_entries stream=codec_name -of json $manifestUrl | ConvertFrom-Json
        if ($LASTEXITCODE -ne 0) { throw 'ffprobe failed' }
        $names = $json.streams.codec_name
        if ($names -notcontains 'h264') { throw 'h264 not found' }
        if ($names -notcontains 'aac') { throw 'aac not found' }
    }

    Check 'ffmpeg DASH movie: декодирование 2 с' {
        $err = Join-Path $outDir 'dash-movie.err'
        Remove-Item $err -ErrorAction SilentlyContinue
        & ffmpeg @('-v', 'error', '-readrate', '1', '-i', $manifestUrl, '-t', '2', '-f', 'null', '-') 2>$err
        if ($LASTEXITCODE -ne 0) { throw "ffmpeg exit ${LASTEXITCODE}: $(Get-Content $err -ErrorAction SilentlyContinue | Select-Object -First 2)" }
        if ((Get-Item $err -ErrorAction SilentlyContinue).Length -gt 0) {
            throw "ffmpeg stderr: $(Get-Content $err | Select-Object -First 2)"
        }
    }

    Check 'ffprobe DASH h265aac: hevc + aac' {
        $h265Url = "http://127.0.0.1:$HttpPort/dash/h265aac/manifest.mpd"
        $h265Manifest = Wait-Http $h265Url 20
        if (-not $h265Manifest) { throw 'H265 DASH manifest did not become ready' }
        $json = & ffprobe -v error -show_entries stream=codec_name -of json $h265Url | ConvertFrom-Json
        if ($LASTEXITCODE -ne 0) { throw 'ffprobe failed' }
        $names = $json.streams.codec_name
        if ($names -notcontains 'hevc') { throw 'hevc not found' }
        if ($names -notcontains 'aac') { throw 'aac not found' }
    }

    Check 'неизвестная презентация возвращает 404' {
        $bad = "http://127.0.0.1:$HttpPort/dash/movie/init/video/doesnotexist"
        try {
            Invoke-WebRequest $bad -UseBasicParsing -TimeoutSec 5 | Out-Null
            throw 'expected 404'
        } catch {
            if ($_.Exception.Response.StatusCode.value__ -ne 404) { throw $_ }
        }
    }
}
finally {
    if (-not $KeepRunning) {
        Stop-Process -Id $server.Id -Force -ErrorAction SilentlyContinue
        Start-Sleep -Milliseconds 500
    }
}

if (Test-Path $log) {
    $errors = Get-Content $log | Where-Object { $_ -match '\[ERR\]|Exception' }
    if ($errors) { Fail 'в логе сервера нет ошибок' ($errors -join ' | ') } else { Pass 'в логе сервера нет ошибок' }
}

Write-Host ''
if ($failures.Count -gt 0) {
    Write-Host "FAILED: $($failures.Count)" -ForegroundColor Red
    exit 1
}
Write-Host 'ALL CHECKS PASSED' -ForegroundColor Green
exit 0
