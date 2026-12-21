# NtVideoStreamer

NtStreamer — ранняя версия локального видеосервера на .NET: транслирует видеофайлы, веб-камеры и тестовую картинку в браузер, плееры и другие программы внутри локальной сети. Каналы, медиатека и настройки управляются из веб-интерфейса.

**Руководство:** [что такое NtStreamer и зачем он нужен](website/docs/intro.mdx) · [как запустить первый канал](website/docs/quick-start.mdx) · [как смотреть трансляцию](website/docs/watch.mdx) · [планы развития](website/docs/roadmap.mdx).

---

## Возможности

### Сейчас
- ✅ **RTSP-сервер** - раздача каналов через RTP/AVP over TCP interleaved (только просмотр; IPv4+IPv6)
- ✅ **RTMP-сервер** - раздача каналов (только просмотр; H.264/AAC/MP3/G.711 в классическом FLV и H.265/VP9/Opus через Enhanced RTMP; IPv4+IPv6; Enhanced-кодеки читают ffmpeg/mpv/E-RTMP, VLC 3.x — только классический FLV)
- ✅ **WebSocket MSE** - live-стриминг через fMP4/WebM для веб-клиентов; fMP4-фрагменты передаются без копирования, очередь клиента ограничена по байтам и учитывается в общем бюджете памяти
- ✅ **MPEG-DASH** - live HTTP-доставка fMP4: динамический MPD, init/media-сегменты, скользящее окно и общий упаковщик на канал
- ✅ **HLS** - live HTTP-доставка muxed A/V fMP4: master/media playlists (`EXT-X-MAP`, `EXT-X-TARGETDURATION`, `EXT-X-MEDIA-SEQUENCE`), окно сегментов и общий упаковщик на канал
- ✅ **HTTP API** + Swagger - управление каналами, источниками, устройствами, хранилищем и метриками
- ✅ **Realtime SignalR** - события каналов и метрики системы/каналов по подписке
- ✅ **Источники:**
  - Видеофайлы (`mp4`, `mkv`, `avi` и др.)
  - Веб-камера: (Media Foundation на Windows, V4L2 + ALSA на Linux)
  - Генератор тестового сигнала (цветные полосы, движущийся квадрат)
- ✅ **Кодеки:**
  - Видео: H.264, H.265, VP8, VP9, MPEG-2, MPEG-4, MJPEG (частично)
  - Аудио: AAC, MP3, Opus, PCM (G.711 a-law/μ-law)
  - Субтитры: MOV_TEXT, SubRip (SRT), WebVTT
- ✅ **Blazor WASM фронтенд** - дашборд, управление каналами, live-диагностика
- ✅ **Телеметрия** - битрейт по трекам (EWMA), метрики подключений, OpenTelemetry
- ✅ **Перекодирование** - нормализация FPS, контроль B-frames, оптимизация GOP
- ✅ **GPU-ускорение** - NVENC, QSV для транскодирования

### В планах ⏳
- **Обработка**
  - Watermark-текст
  - Фильтры
  - Аудио-обработка
- **Протоколы**
  - WebRTC
  - TS-вариант для HLS
- **Источники**
  - Desktop capture
  - RTSP-источник
  - RTMP-источник

---

## Архитектура

Поток данных: **источники → каналы → доставка**

```mermaid
flowchart TB
    subgraph Sources["Источники (Sources)"]
        direction LR
        File["Видеофайл"]
        Device["Устройства захвата \n(MF/V4L2 + ALSA"]
        Gen["Генератор"]
        RtspCam["⏳ RTSP-источник"]
        RtmpSrc["⏳ RTMP-источник"]
    end

    subgraph Core["Streaming Core (Application)"]
        direction LR
        SM["SourceManager"]
        MC["MediaChannel"]
        Subs["Подписчики\nRTSP / RTMP / Delivery"]
        SM --> MC --> Subs
    end

    subgraph Delivery["Доставка (Delivery + протоколы)"]
        direction LR
        MSE["WebSocket MSE\nfMP4 / WebM"]
        DASH["HTTP MPEG-DASH\nfMP4 + MPD"]
        HLS["HTTP HLS\nmuxed fMP4 + m3u8"]
        RTSP["RTSP / RTP"]
        RTMP["RTMP\nclassic FLV / Enhanced RTMP"]
        Planned["⏳ WebRTC / HLS TS"]
    end

    File --> SM
    Device --> SM
    Gen --> SM
    RtspCam --> SM
    RtmpSrc --> SM
    Subs --> MSE
    Subs --> DASH
    Subs --> HLS
    Subs --> RTSP
    Subs --> RTMP
    Subs -.-> Planned
```

`NtStreamer.Delivery` объединяет HTTP/WS-доставку: `Common` (refcount-буферы
`MediaBufferLease`, общий бюджет памяти, TTL-сессии HTTP-зрителей, выбор fMP4-треков),
`Dash`, `Hls`, `Mse`. RTSP и RTMP остаются отдельными протокольными проектами.

### Поток пакета от источника до клиента

```mermaid
sequenceDiagram
    participant Source as Источник (File / Device / Generator)
    participant Channel as MediaChannel
    participant Sub as Подписчик (MSE / DASH / HLS / RTSP / RTMP)
    participant Pack as Упаковка (fMP4/WebM, DASH/HLS-сегменты, RTP, RTMP)
    participant Client as Клиент
    participant Metrics as IMetricsSink

    Source->>Channel: Publish(PooledMediaPacket)
    Channel->>Channel: Журнал + replay с keyframe для новых
    Channel->>Sub: Bounded-очередь подписчика
    Sub->>Pack: Упаковка пакета трека
    Pack->>Client: WebSocket / HTTP (DASH/HLS) / RTP interleaved / RTMP-чанки
    Source-->>Metrics: события битрейта и стадий
    Channel-->>Metrics: события подписчиков и пакетов
```

---

## Установка

.NET на целевой машине не нужен: сервер self-contained, веб-клиент встроен.

- **Windows** - запустить `NtStreamer-<version>-win-x64.msi`; сервер ставится как служба `NtStreamer`.
- **Linux (Debian/Ubuntu)** - `sudo apt install ./NtStreamer_<version>_amd64.deb`; сервер ставится как служба systemd `ntstreamer`.

Веб-интерфейс: `http://<host>:8080`, RTSP: порт `8554`, RTMP: порт `1935`. RTSP и RTMP слушают dual-mode IPv4+IPv6, поэтому `localhost` и доменные имена работают так же, как `127.0.0.1`. DASH доступен по адресу `http://<host>:8080/dash/<path>/manifest.mpd`, HLS — по `http://<host>:8080/hls/<path>/master.m3u8` (ссылки `DASH`/`HLS` также есть в playback-опциях канала). Существующий конфиг при обновлении не перезаписывается.

Настройки упаковки и сегментной доставки находятся в секции `Muxer` конфига:
`Fmp4FragmentMs`, `WebmClusterMs`, `SegmentDurationMs`, `WindowSegments`, `IdleTimeoutSeconds`, `MaxTotalSegmentBytes`, `MaxActiveStreams`.

| ОС | Конфиг |
|----|--------|
| Windows | `C:\ProgramData\NtStreamer\server_config.json` |
| Linux | `/etc/ntstreamer/server_config.json` |

---

## Сборка

```bash
# Сборка и тесты
dotnet build NtStreamer.sln
dotnet test NtStreamer.sln

# Сервер (HTTP 8080, RTSP 8554, RTMP 1935)
dotnet run --project src/NtStreamer.App -- run
dotnet run --project src/NtStreamer.App -- run -c path/to/server_config.json

# Точечные проверки доставки
dotnet test tests/Delivery.Tests/Delivery.Tests.csproj
dotnet test tests/Dash.Tests/Dash.Tests.csproj
dotnet test tests/Hls.Tests/Hls.Tests.csproj
dotnet test tests/Mse.Tests/Mse.Tests.csproj
pwsh tests/integration/dash/check.ps1
pwsh tests/integration/rtmp/check.ps1

# Веб-клиент (http://localhost:7255, подключается к серверу на localhost:8080)
dotnet run --project frontend/NtStreamer.Client.Web/Client.Web.csproj
```

Без `-c` сервер берёт конфиг из `LocalApplicationData/NtStreamer/server_config.json`
(`%LOCALAPPDATA%\NtStreamer` на Windows, `~/.local/share/NtStreamer` на Linux).

Полная сборка с установщиками
```
# Windows: публикация + MSI
build.bat

# Linux: публикация + .deb
./build.sh
```

### Зависимости для сборки

| Зависимость | Нужна для | Как поставить |
|-------------|-----------|---------------|
| **.NET 10 SDK** | сборка всего решения | <https://dotnet.microsoft.com/download> |
| **Workload `wasm-tools`** | AOT-компиляция Blazor WASM | `dotnet workload install wasm-tools` |
| **`dpkg-deb`** | сборка `.deb` (Linux) | есть в Debian/Ubuntu (пакет `dpkg`) |
| **WiX Toolset 5** | сборка MSI (Windows) | НЕ ставится отдельно - восстанавливается из NuGet |

---

## Документация

Подробнее - в [`docs/`](docs/):
- [Описание проекта](docs/1.%20Описание.md)
- [Протоколы и форматы](docs/2.%20Протоколы%20и%20форматы%20видеотрансляций.md)
- [Архитектура и дизайн](docs/3.%20Архитектура%20и%20Дизайн.md)
- [Streaming Core](docs/4.%20Streaming%20Core.md)
- [Телеметрия](docs/5.%20Телеметрия%20метрик.md)
