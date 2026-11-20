# NtVideoStreamer

Любительский проект видеосервера на .NET для организации домашних и персональных видеотрансляций: видеонаблюдение, стриминг медиатеки, трансляция с веб-камер.

---

## Возможности

### Сейчас
- ✅ **RTSP-сервер** - приём и раздача потоков через RTP (UDP/TCP)
- ✅ **WebSocket MSE** - live-стриминг через fMP4 для веб-клиентов
- ✅ **HTTP API** + Swagger - управление каналами, источниками, метриками
- ✅ **Источники:**
  - Видеофайлы (`mp4`, `mkv`, `avi`)
  - Генератор тестового сигнала (цветные полосы, движущийся квадрат)
- ✅ **Кодеки:**
  - Видео: H.264, H.265, H.266 (VVC), VP8, VP9, MPEG-2, MPEG-4, MJPEG (частично)
  - Аудио: AAC, MP3, Opus, PCM (G.711 a-law/μ-law)
  - Субтитры: MOV_TEXT, SubRip (SRT), WebVTT
- ✅ **Blazor WASM фронтенд** - дашборд, управление каналами, live-диагностика
- ✅ **Телеметрия** - битрейт по трекам (EWMA), метрики подключений, OpenTelemetry
- ✅ **Перекодирование** - нормализация FPS, контроль B-frames, оптимизация GOP
- ✅ **GPU-ускорение** - NVENC, AMF, QSV для транскодирования

### В планах ⏳
- **Обработка**
  - Watermark-текст
  - Фильтры
  - Аудио-обработка
- **Протоколы**
  - WebRTC
  - HLS
  - RTMP
- **Источники**  
  - Веб-камера
  - Desktop capture
  - RTSP-источник
  - RTMP-источник	 

---

## Архитектура

Три слоя: **Источники** -> **Ядро** -> **Протоколы**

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

## Сборка

```bash
# Windows
build.bat              # RID по умолчанию win-x64
build.bat <RID>        # явный RID (см. примечание про FFMpeg.runtime ниже)

# Linux / macOS
./build.sh             # RID по умолчанию linux-x64
./build.sh <RID>       # явный RID
```

### Зависимости для сборки

| Зависимость | Нужна для | Как поставить |
|-------------|-----------|---------------|
| **.NET 10 SDK** | сборка всего решения | <https://dotnet.microsoft.com/download> |
| **Workload `wasm-tools`** | AOT-компиляция Blazor WASM (шаг 2) | `dotnet workload install wasm-tools` |
| **нативный FFmpeg 6.1** | рантайм бэкенда (декод/энкод) | НЕ ставится отдельно - тянется NuGet-пакетом `FFMpeg.runtime`, его нативные библиотеки (`avcodec-60.dll` / `libavcodec.so.60` и др.) |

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
      "storageFileId": "9c1f2a34-7b6c-4d5e-8f90-1a2b3c4d5e6f",
      "transcoding": {
        "video": { "codec": "H264", "bitrate": 2000000 }
      }
    }
  ]
}
```

Поддерживаемые типы источников:
- `"generator"` - тестовый сигнал (настраиваемые ширина, высота, FPS, кодек: `H264`, `HEVC`, `VVC`, `VP8`, `VP9`, `MPEG2VIDEO`, `MPEG4`, `MJPEG`; если `videoCodec` не указан - используется `H264`)
- `"file"` - видеофайл (`mp4`, `mkv`, `avi`) из медиахранилища: `storageFileId` - идентификатор записи,
  отданный `POST /api/v1/storage/files`. Без перекодирования (`transcoding: null`) файл отдаётся как есть.

Имя поля в конфиге - camelCase. Путь к файлу на диске сервера каналу больше не задать: файл берётся
только из медиахранилища. Старые записи с `filePath` сервер по-прежнему читает и запускает (с
предупреждением в лог), но правка такого канала через API переводит его на `storageFileId`.

---

## Документация

Подробнее - в [`docs/`](docs/):
- [Описание проекта](docs/1.%20Описание.md)
- [Архитектура и дизайн](docs/3.%20Архитектура%20и%20Дизайн.md)
- [Streaming Core](docs/4.%20Streaming%20Core.md)
- [Телеметрия](docs/5.%20Телеметрия%20метрик.md)
- [Протоколы и форматы](docs/2.%20Протоколы%20и%20форматы%20видеотрансляций.md)
