# NtVideoStreamer

Любительский проект видеосервера на .NET для организации домашних и персональных видеотрансляций: видеонаблюдение, стриминг медиатеки, трансляция с веб-камер.

---

## Возможности

### Сейчас
- ✅ **RTSP-сервер** — приём и раздача потоков через RTP (UDP/TCP)
- ✅ **HTTP API** + Swagger — управление каналами, источниками, метриками
- ✅ **Источники:**
  - Видеофайлы (`mp4`, `mkv`, `avi`)
  - Генератор тестового сигнала (цветные полосы, движущийся квадрат)
- ✅ **Транскодирование** через FFmpeg (H.264, H.265, VP8, VP9)
- ✅ **Blazor WASM фронтенд** — дашборд, управление каналами, live-диагностика
- ✅ **Телеметрия** — битрейт по трекам (EWMA), метрики подключений, OpenTelemetry

### В планах ⏳
| Протоколы | Источники | Функции |
|-----------|-----------|---------|
| ⏳ RTMP | ⏳ RTSP-камера | ⏳ Запись потоков |
| ⏳ WebRTC | ⏳ RTMP-источник | ⏳ WebSocket |
| ⏳ HLS | ⏳ Веб-камера | ⏳ Субтитры |
| ⏳ SRT | | |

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
      "fps": 25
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
- `"generator"` — тестовый сигнал (настраиваемые ширина, высота, FPS)
- `"file"` — видеофайл (`mp4`, `mkv`, `avi`) с опциональным зацикливанием

---

## Документация

Подробнее — в каталоге [`docs/`](docs/):
- [Описание проекта](docs/1.%20Описание.md)
- [Протоколы и форматы](docs/2.%20Протоколы%20и%20форматы%20видеотрансляций.md)
- [Архитектура и дизайн](docs/3.%20Архитектура%20и%20Дизайн.md)
- [Streaming Core](docs/4.%20Streaming%20Core.md)
