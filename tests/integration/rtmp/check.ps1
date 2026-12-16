#requires -Version 7.0
<#
    Интеграционная проверка RTMP (и RTSP как регрессии) против собранного сервера.

    Требования: ffmpeg/ffprobe в PATH, собранный src/NtStreamer.App.
    Всё, что создаётся, лежит в -WorkDir (по умолчанию во временной папке).

    Пример:
        pwsh tests/integration/rtmp/check.ps1
        pwsh tests/integration/rtmp/check.ps1 -KeepRunning
#>
param(
    [string]$Exe = '',
    [string]$WorkDir = (Join-Path $env:TEMP 'ntstreamer-rtmp-it'),
    [int]$RtmpPort = 19350,
    [int]$RtspPort = 18554,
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
$log = Join-Path $WorkDir 'server.out.log'
$errLog = Join-Path $WorkDir 'server.err.log'
$outDir = Join-Path $WorkDir 'out'
$pidFile = Join-Path $WorkDir 'server.pid'

$channels = @(
    @{ Path = 'movie'; Codecs = @('h264', 'aac') },
    @{ Path = 'h265aac'; Codecs = @('hevc', 'aac') },
    @{ Path = 'h265opus'; Codecs = @('hevc', 'opus') },
    @{ Path = 'h264opus'; Codecs = @('h264', 'opus') },
    @{ Path = 'h264mp3'; Codecs = @('h264', 'mp3') },
    @{ Path = 'h264alaw'; Codecs = @('h264', 'pcm_alaw') },
    @{ Path = 'vp9opus'; Codecs = @('vp9', 'opus') },
    @{ Path = 'vp9aac'; Codecs = @('vp9', 'aac') },
    @{ Path = 'vp9'; Codecs = @('vp9') },
    @{ Path = 'test'; Codecs = @('h264') }
)

$failures = [System.Collections.Generic.List[string]]::new()

function Pass([string]$name) {
    Write-Host "PASS  $name" -ForegroundColor Green
}

function Fail([string]$name, $message) {
    $script:failures.Add($name)
    Write-Host "FAIL  $name : $message" -ForegroundColor Red
}

function Check([string]$name, [scriptblock]$body) {
    try { & $body; Pass $name } catch { Fail $name $_.Exception.Message }
}

function Wait-Port([int]$port, [int]$timeoutSeconds = 60) {
    $deadline = (Get-Date).AddSeconds($timeoutSeconds)
    while ((Get-Date) -lt $deadline) {
        try {
            $client = [System.Net.Sockets.TcpClient]::new()
            $client.Connect('127.0.0.1', $port)
            $client.Close()
            return $true
        } catch {
            Start-Sleep -Milliseconds 250
        }
    }
    return $false
}

function Ensure-Media([string]$file, [string[]]$ffargs) {
    if (Test-Path $file) { return }

    Write-Host "Generating $([IO.Path]::GetFileName($file))..."
    & ffmpeg @ffargs
    if ($LASTEXITCODE -ne 0) {
        throw "failed to generate $file"
    }
}

function Record-Stream([string]$name, [string]$url, [int]$seconds) {
    $file = Join-Path $outDir "$name.nut"
    $err = Join-Path $outDir "$name.err"
    Remove-Item $file, $err -ErrorAction SilentlyContinue

    $argLine = "-v error -y -i $url -t $seconds -c copy `"$file`""
    $process = Start-Process -FilePath 'ffmpeg' -ArgumentList $argLine -RedirectStandardError $err -PassThru -NoNewWindow
    $process | Wait-Process -Timeout 40 -ErrorAction SilentlyContinue
    if (-not $process.HasExited) {
        Stop-Process -Id $process.Id -Force
        throw "ffmpeg timed out for $url"
    }
    if ($process.ExitCode -ne 0) {
        $details = (Get-Content $err -ErrorAction SilentlyContinue | Select-Object -First 2) -join ' | '
        throw "ffmpeg exit $($process.ExitCode): $details"
    }
    if (-not (Test-Path $file) -or (Get-Item $file).Length -lt 50000) {
        throw "recording is empty: $file"
    }
    return $file
}

function Assert-Streams([string]$file, [string[]]$codecs) {
    $probe = & ffprobe -v error -show_entries stream=codec_name -of csv=p=0 $file
    if ($LASTEXITCODE -ne 0) { throw "ffprobe failed for $file" }
    foreach ($codec in $codecs) {
        if ($probe -notcontains $codec) { throw "stream '$codec' not found in $file" }
    }
}

function Assert-Decodes([string]$name, [string]$url) {
    $err = Join-Path $outDir "decode-$name.err"
    Remove-Item $err -ErrorAction SilentlyContinue
    $argLine = "-v error -i $url -t 1 -f null -"
    $process = Start-Process -FilePath 'ffmpeg' -ArgumentList $argLine -RedirectStandardError $err -PassThru -NoNewWindow
    $process | Wait-Process -Timeout 30 -ErrorAction SilentlyContinue
    if (-not $process.HasExited) {
        Stop-Process -Id $process.Id -Force
        throw "decode timed out for $url"
    }
    if ($process.ExitCode -ne 0) {
        $details = (Get-Content $err -ErrorAction SilentlyContinue | Select-Object -First 2) -join ' | '
        throw "decode exit $($process.ExitCode): $details"
    }
    if ((Get-Item $err -ErrorAction SilentlyContinue).Length -gt 0) {
        throw "decode errors: $((Get-Content $err | Select-Object -First 2) -join ' | ')"
    }
}

if (-not (Test-Path $Exe)) { throw "Server executable not found: $Exe. Build the solution first." }
foreach ($tool in 'ffmpeg', 'ffprobe') {
    if (-not (Get-Command $tool -ErrorAction SilentlyContinue)) { throw "$tool not found in PATH" }
}

New-Item -ItemType Directory -Force $WorkDir, $mediaDir, $outDir | Out-Null
Copy-Item $configSource $config -Force

$source = @('-v', 'error', '-y',
    '-f', 'lavfi', '-i', 'testsrc2=size=640x480:rate=25',
    '-f', 'lavfi', '-i', 'sine=frequency=440:sample_rate=48000',
    '-t', '60')

Ensure-Media (Join-Path $mediaDir 'test.mp4') ($source + @(
    '-c:v', 'libx264', '-preset', 'veryfast', '-pix_fmt', 'yuv420p', '-g', '50',
    '-c:a', 'aac', '-b:a', '128k', '-shortest', (Join-Path $mediaDir 'test.mp4')))

Ensure-Media (Join-Path $mediaDir 'h265_aac.mkv') ($source + @(
    '-c:v', 'libx265', '-preset', 'ultrafast', '-pix_fmt', 'yuv420p', '-g', '50',
    '-c:a', 'aac', '-b:a', '128k', '-shortest', (Join-Path $mediaDir 'h265_aac.mkv')))

Ensure-Media (Join-Path $mediaDir 'h265_opus.mkv') ($source + @(
    '-c:v', 'libx265', '-preset', 'ultrafast', '-pix_fmt', 'yuv420p', '-g', '50',
    '-c:a', 'libopus', '-b:a', '96k', '-shortest', (Join-Path $mediaDir 'h265_opus.mkv')))

Ensure-Media (Join-Path $mediaDir 'h264_opus.mkv') ($source + @(
    '-c:v', 'libx264', '-preset', 'veryfast', '-pix_fmt', 'yuv420p', '-g', '50',
    '-c:a', 'libopus', '-b:a', '96k', '-shortest', (Join-Path $mediaDir 'h264_opus.mkv')))

Ensure-Media (Join-Path $mediaDir 'h264_mp3.mkv') ($source + @(
    '-c:v', 'libx264', '-preset', 'veryfast', '-pix_fmt', 'yuv420p', '-g', '50',
    '-c:a', 'libmp3lame', '-b:a', '128k', '-shortest', (Join-Path $mediaDir 'h264_mp3.mkv')))

Ensure-Media (Join-Path $mediaDir 'h264_alaw.mov') ($source + @(
    '-c:v', 'libx264', '-preset', 'veryfast', '-pix_fmt', 'yuv420p', '-g', '50',
    '-c:a', 'pcm_alaw', '-shortest', (Join-Path $mediaDir 'h264_alaw.mov')))

Ensure-Media (Join-Path $mediaDir 'vp9_opus.webm') ($source + @(
    '-c:v', 'libvpx-vp9', '-deadline', 'realtime', '-cpu-used', '8', '-b:v', '1M', '-g', '50',
    '-c:a', 'libopus', '-b:a', '96k', '-shortest', (Join-Path $mediaDir 'vp9_opus.webm')))

Ensure-Media (Join-Path $mediaDir 'vp9.webm') ($source + @(
    '-c:v', 'libvpx-vp9', '-deadline', 'realtime', '-cpu-used', '8', '-b:v', '1M', '-g', '50',
    '-an', (Join-Path $mediaDir 'vp9.webm')))

Ensure-Media (Join-Path $mediaDir 'vp9_aac.mkv') ($source + @(
    '-c:v', 'libvpx-vp9', '-deadline', 'realtime', '-cpu-used', '8', '-b:v', '1M', '-g', '50',
    '-c:a', 'aac', '-b:a', '128k', '-shortest', (Join-Path $mediaDir 'vp9_aac.mkv')))

if (Test-Path $pidFile) {
    Stop-Process -Id ([int](Get-Content $pidFile)) -Force -ErrorAction SilentlyContinue
    Start-Sleep -Seconds 1
}

$argLine = 'run -c "' + $config + '"'
$server = Start-Process -FilePath $Exe -ArgumentList $argLine -WorkingDirectory $WorkDir `
    -RedirectStandardOutput $log -RedirectStandardError $errLog -PassThru
$server.Id | Set-Content $pidFile

try {
    if (-not (Wait-Port $RtmpPort)) { throw "RTMP port $RtmpPort did not open; see $log" }

    Check 'старт: RTMP и RTSP слушают' {
        $lines = Get-Content $log -ErrorAction SilentlyContinue
        if (-not ($lines -match 'RTMP listening')) { throw 'no RTMP listening line' }
        if (-not ($lines -match 'RTSP listening')) { throw 'no RTSP listening line' }
    }

    foreach ($channel in $channels) {
        $path = $channel.Path
        $codecs = $channel.Codecs
        $label = $codecs -join '+'
        $url = "rtmp://127.0.0.1:$RtmpPort/live/$path"

        Check "ffprobe RTMP /live/$path ($label)" {
            $probeErr = Join-Path $outDir "probe-$path.err"
            Remove-Item $probeErr -ErrorAction SilentlyContinue
            $json = & ffprobe -v warning -show_entries stream=codec_name -of json $url 2>$probeErr | ConvertFrom-Json
            if ($LASTEXITCODE -ne 0) { throw 'ffprobe failed' }
            $names = $json.streams.codec_name
            foreach ($codec in $codecs) {
                if ($names -notcontains $codec) { throw "stream '$codec' not found" }
            }
            if ((Get-Item $probeErr -ErrorAction SilentlyContinue).Length -gt 0) {
                throw "ffprobe warnings: $((Get-Content $probeErr | Select-Object -First 2) -join ' | ')"
            }
        }

        Check "запись RTMP $path ($label)" {
            $file = Record-Stream "rec-$path" $url 2
            Assert-Streams $file $codecs
        }

        Check "декодирование RTMP $path ($label)" {
            Assert-Decodes $path $url
        }
    }

    Check 'короткий адрес /movie' {
        $file = Record-Stream 'alias' "rtmp://127.0.0.1:$RtmpPort/movie" 2
        Assert-Streams $file @('h264', 'aac')
    }

    Check 'RTMP /live/movie через localhost' {
        $json = & ffprobe -v error -show_entries stream=codec_name -of json "rtmp://localhost:$RtmpPort/live/movie" | ConvertFrom-Json
        if ($LASTEXITCODE -ne 0) { throw 'ffprobe failed' }
        $names = $json.streams.codec_name
        if ($names -notcontains 'h264') { throw 'h264 not found' }
        if ($names -notcontains 'aac') { throw 'aac not found' }
    }

    Check 'publish отклоняется' {
        $publishErr = Join-Path $outDir 'publish.err'
        $argLine = "-v error -re -f lavfi -i testsrc2=size=320x240:rate=25 -t 1 -c:v libx264 -f flv rtmp://127.0.0.1:$RtmpPort/live/test"
        $process = Start-Process -FilePath 'ffmpeg' -ArgumentList $argLine -RedirectStandardError $publishErr -PassThru -NoNewWindow
        $process | Wait-Process -Timeout 20 -ErrorAction SilentlyContinue
        if (-not $process.HasExited) { Stop-Process -Id $process.Id -Force; throw 'publish did not fail' }
        if ($process.ExitCode -eq 0) { throw 'publish unexpectedly succeeded' }
        $text = Get-Content $publishErr -ErrorAction SilentlyContinue | Out-String
        if ($text -notmatch 'does not accept publishing') { throw "unexpected publish error: $text" }
    }

    Check 'RTSP /movie: h264 + aac (регрессия)' {
        $json = & ffprobe -v error -rtsp_transport tcp -show_entries stream=codec_name -of json "rtsp://127.0.0.1:$RtspPort/movie" | ConvertFrom-Json
        if ($LASTEXITCODE -ne 0) { throw 'ffprobe failed' }
        $names = $json.streams.codec_name
        if ($names -notcontains 'h264') { throw 'h264 not found' }
        if ($names -notcontains 'aac') { throw 'aac not found' }
    }

    Check 'RTSP /movie через localhost' {
        $json = & ffprobe -v error -rtsp_transport tcp -show_entries stream=codec_name -of json "rtsp://localhost:$RtspPort/movie" | ConvertFrom-Json
        if ($LASTEXITCODE -ne 0) { throw 'ffprobe failed' }
        $names = $json.streams.codec_name
        if ($names -notcontains 'h264') { throw 'h264 not found' }
        if ($names -notcontains 'aac') { throw 'aac not found' }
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
    if ($errors) {
        Fail 'в логе сервера нет ошибок' ($errors -join ' | ')
    } else {
        Pass 'в логе сервера нет ошибок'
    }
}

Write-Host ''
if ($failures.Count -gt 0) {
    Write-Host "FAILED: $($failures.Count)" -ForegroundColor Red
    exit 1
}

Write-Host 'ALL CHECKS PASSED' -ForegroundColor Green
exit 0
