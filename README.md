# NtVideoStreamer

Любительский проект видеосервера на .NET для организации домашних и персональных видеотрансляций: видеонаблюдение, стриминг медиатеки, трансляция с веб-камер.

---

## Возможности

### Сейчас
- ✅ **RTSP-сервер** — приём и раздача потоков через RTP (UDP/TCP)
- ✅ **WebSocket MSE** — live-стриминг через fMP4 для веб-клиентов
- ✅ **HTTP API** + Swagger — управление каналами, источниками, метриками
- ✅ **Источники:**
  - Видеофайлы (`mp4`, `mkv`, `avi`)
  - Генератор тестового сигнала (цветные полосы, движущийся квадрат)
- ✅ **Кодеки:**
  - Видео: H.264, H.265, H.266 (VVC), VP8, VP9, MPEG-2, MPEG-4, MJPEG (частично)
  - Аудио: AAC, MP3, Opus, PCM (G.711 a-law/μ-law)
  - Субтитры: MOV_TEXT, SubRip (SRT), WebVTT
- ✅ **Blazor WASM фронтенд** — дашборд, управление каналами, live-диагностика
- ✅ **Телеметрия** — битрейт по трекам (EWMA), метрики подключений, OpenTelemetry
- ✅ **Перекодирование** — нормализация FPS, контроль B-frames, оптимизация GOP
- ✅ **GPU-ускорение** — NVENC, AMF, QSV для транскодирования

### В планах ⏳
| Обработка | Протоколы | Источники | Видеонаблюдение |
|-----------|-----------|-----------|-----------------|
| ⏳ Watermark, текст | ⏳ WebRTC | ⏳ RTSP-камера | ⏳ Запись потоков |
| ⏳ Фильтры, шейдеры | ⏳ HLS | ⏳ Веб-камера | ⏳ Детекция движения |
| ⏳ Стабилизация | ⏳ SRT | ⏳ RTMP-источник | ⏳ ONVIF |
| ⏳ Аудио обработка | ⏳ Push (RTMP) | ⏳ Desktop capture | ⏳ PTZ-контроль |

Подробнее — в [ROADMAP.md](ROADMAP.md)

---

## Архитектура

Три слоя: **Источники** → **Ядро** → **Протоколы**

```mermaid
graph TB
    subgraph Sources["📹 Источники"]
        direction LR
        File["✅ Видеофайл"]
        Gen["✅ Генератор"]
        RtspCam["⏳ RTSP источник \n (planned)"]
        RtmpSrc["⏳ RTMP источник \n (planned)"]
    end

    subgraph Core["⚙️ Streaming Core"]
        SM["Source Manager"]
        MC["Media Subscribers"]
    end

    subgraph Protocols["🌐 Протоколы"]
        direction LR
        RTSP["✅ RTSP "]
        RTMP["⏳ RTMP \n (planned)"]
        WebRTC["⏳ WebRTC \n (planned)"]
        MSE["✅ MSE \n (fMp4) "]
        HLS["⏳ HLS \n (planned)"]
    end

    File --> SM
    Gen --> SM
    RtspCam --> SM
    RtmpSrc --> SM
    SM --> MC

    MC --> RTSP
    MC --> RTMP
    MC --> WebRTC
    MC --> HLS
    MC --> MSE
```

### Pipeline трансляции

```mermaid
sequenceDiagram
    participant Source as Источник
    participant Channel as Медиа-канал
    participant Track as Трек
    participant Adapter as Адаптер
    participant Client as Клиент

    Source->>Channel: Кадры / пакеты
    Channel->>Track: Демультиплексация
    Track->>Adapter: RTSP-сессия
    Adapter->>Client: RTP-пакеты
    Track->>Track: Битрейт (EWMA)
```

### Структура проектов

```mermaid
graph LR
    subgraph src["src/"]
        App["App (CLI)"]
        Core["Core"]
        Cfg["Core.Configuration"]
        AppSvc["Application"]
        Codec["Codec (FFmpeg)"]
        Rtsp["Rtsp"]
        Rtp["Rtp"]
        Http["Http"]
        Sources["Sources"]
        Sdk["SDK"]
        Telemetry["Telemetry"]
    end

    subgraph frontend["frontend/"]
        Web["Frontend.Web"]
        Shared["Frontend.Shared"]
        Maui["Frontend.App"]
    end

    App --> Core & Cfg & AppSvc & Rtsp & Http
    AppSvc --> Sources & Codec & Telemetry
    Rtsp --> Rtp
    Web --> Shared & Sdk
    Maui --> Shared
```

---

## Быстрый старт

```bash
# Сборка
dotnet build NtStreamer.sln

# Тесты
dotnet test NtStreamer.sln

# Запуск сервера
dotnet run --project src/NtStreamer.App

# Запуск фронтенда
dotnet run --project frontend/Frontend.Web
```

Платформа: **.NET 10** | Порты по умолчанию: HTTP `8080`, RTSP `8554`

---

## Сборка и публикация

Для релизной сборки используются скрипты в корне проекта. Они собирают **self-contained** бэкенд
(один исполняемый файл), собирают **Blazor WASM** фронтенд и укладывают его в `wwwroot` рядом с бэкендом.

```bash
# Windows
build.bat              # RID по умолчанию win-x64
build.bat <RID>        # явный RID (см. примечание про FFMpeg.runtime ниже)

# Linux / macOS
./build.sh             # RID по умолчанию linux-x64
./build.sh <RID>       # явный RID
```

Результат — в `publish/NtStreamer-<RID>/`: самодостаточный `NtStreamer.App(.exe)` и папка `wwwroot/` с фронтендом.
Бэкенд под `linux-x64` можно кросс-собрать и с Windows (нативы ffmpeg для linux-x64 лежат в том же NuGet-пакете).

### Что делает скрипт (по шагам)

1. **Бэкенд** — `dotnet publish src/NtStreamer.App/App.csproj -c Release -r <RID> --sc -o publish/NtStreamer-<RID>`
   с флагами `PublishSingleFile=true`, `PublishTrimmed=true`, `DebugType=None` (режим тримминга `partial` задан в `App.csproj`).
2. **Фронтенд** — `dotnet publish frontend/Frontend.Web/Frontend.Web.csproj -c Release -o publish/frontend-dist`
   с `RunAOTCompilation=true` и `CompressionEnabled=false`.
3. **Склейка** — из выходной папки фронтенда копируется только `wwwroot/` в папку сборки бэкенда.

### Зависимости для сборки

| Зависимость | Нужна для | Как поставить |
|-------------|-----------|---------------|
| **.NET 10 SDK** | сборка всего решения | <https://dotnet.microsoft.com/download> |
| **Workload `wasm-tools`** | AOT-компиляция Blazor WASM (шаг 2) | `dotnet workload install wasm-tools` |
| **нативный FFmpeg 6.1** | рантайм бэкенда (декод/энкод) | НЕ ставится отдельно — тянется NuGet-пакетом `FFMpeg.runtime`, его нативные библиотеки (`avcodec-60.dll` / `libavcodec.so.60` и др.) автоматически копируются в папку публикации рядом с exe |

Примечания по зависимостям:
- Скрипт проверяет наличие `wasm-tools` и прерывается с подсказкой, если workload не установлен.
- `FFmpeg.AutoGen` (управляемые обёртки) — тоже NuGet-пакет; версия `6.1.0.1` согласована с `FFMpeg.runtime 6.1.1`.
- Пакет `FFMpeg.runtime` содержит нативные библиотеки только для `win-x64` и `linux-x64` — для других RID бэкенд соберётся, но FFmpeg в рантайме не найдётся.
- Скрипты собирают только `App.csproj` и `Frontend.Web.csproj`. Команда `dotnet build NtStreamer.sln` из
  «Быстрого старта» захватывает ещё и `Frontend.App` (MAUI, целится в `net10.0-windows…`) — для неё на Windows
  нужен workload **`maui`** (`dotnet workload install maui`) и Windows SDK; сами скрипты релизной сборки MAUI не требуют.

### Размер и AOT

- **AOT фронтенда**: `RunAOTCompilation=true` прогоняет .NET IL через `mono` AOT (`emcc`/`wasm-ld`) и кладёт
  откомпилированные модули в `dotnet.native.wasm`. Загрузка фронтенда становится **больше по байтам**,
  но старт и исполнение в разы быстрее (нет JIT-прогрева интерпретатора).
  Флаг `PublishAot` (NativeAOT) для `browser-wasm` в .NET 10 **не поддерживается** (`NETSDK1203`) — используйте именно `RunAOTCompilation`.
- **Отключённое сжатие**: `CompressionEnabled=false` убирает дубликаты `.br`/`.gz`. Скрипт рассчитан на то,
  что `wwwroot` кладётся внутрь бэкенда, который раздаёт статику через `app.UseStaticFiles(...)` —
  этот middleware **не** согласовывает предсжатые `.br`/`.gz`, то есть дубликаты всё равно не отдавались
  и их удаление уменьшает размер сборки без изменения сетевого трафика.
  > Если захотите отдавать Brotli из предсжатых файлов — замените `UseStaticFiles` на
  > `app.MapStaticAssets()` (API .NET 9+, само выполняет content-negotiation по `.br`/`.gz`)
  > и верните `CompressionEnabled=true` (или уберите флаг) в скриптах.
- **Тримминг бэкенда** (`PublishTrimmed=true`) убирает неиспользуемый IL из self-contained рантайма.
  Предупреждения `IL2026`/`IL2104` в логе сборки — это reflection-зависимые места (Swagger, Serilog.Settings.Configuration,
  `ReadFromJsonAsync` в SDK без source-gen контекста); они не ломают сборку, но при переводе `TrimMode` в `full`
  потребуют root-дескрипторов или source-ген JSON.

---

## Конфигурация

```json
{
  "http": { "port": 8080 },
  "rtsp": { "port": 8554 },
  "common": {
    "cache_gops": 1,
    "cache_max_packets": 64,
    "cache_max_duration_ms": 3000
  },
  "sources": [
    {
      "type": "generator",
      "path": "test",
      "enabled": true,
      "width": 640,
      "height": 480,
      "fps": 25,
      "videoCodec": "HEVC"
    },
    {
      "type": "file",
      "path": "demo",
      "enabled": false,
      "file_path": "C:/videos/sample.mp4",
      "loop": true
    }
  ]
}
```

Поддерживаемые типы источников:
- `"generator"` — тестовый сигнал (настраиваемые ширина, высота, FPS, кодек: `H264`, `HEVC`, `VVC`, `VP8`, `VP9`, `MPEG2VIDEO`, `MPEG4`, `MJPEG`; если `videoCodec` не указан — используется `H264`)
- `"file"` — видеофайл (`mp4`, `mkv`, `avi`) с опциональным зацикливанием

---

## Документация

Подробнее — в каталоге [`docs/`](docs/):
- [Описание проекта](docs/1.%20Описание.md)
- [Протоколы и форматы](docs/2.%20Протоколы%20и%20форматы%20видеотрансляций.md)
- [Архитектура и дизайн](docs/3.%20Архитектура%20и%20Дизайн.md)
- [Streaming Core](docs/4.%20Streaming%20Core.md)
