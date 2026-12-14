# NtVideoStreamer

Любительский проект видеосервера на .NET для организации домашних и персональных видеотрансляций: видеонаблюдение, стриминг медиатеки, трансляция с веб-камер.

---

## Возможности

### Сейчас
- ✅ **RTSP-сервер** - приём и раздача потоков через RTP (UDP/TCP)
- ✅ **RTMP-сервер** - раздача каналов в VLC/ffmpeg (только просмотр; H.264/AAC/MP3/G.711 и Enhanced RTMP: H.265/VP9/Opus)
- ✅ **WebSocket MSE** - live-стриминг через fMP4 для веб-клиентов
- ✅ **HTTP API** + Swagger - управление каналами, источниками, метриками
- ✅ **Источники:**
  - Видеофайлы (`mp4`, `mkv`, `avi` и др.)
  - Генератор тестового сигнала (цветные полосы, движущийся квадрат)
- ✅ **Кодеки:**
  - Видео: H.264, H.265, VP8, VP9, MPEG-2, MPEG-4, MJPEG (частично)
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
  - MPEG-DASH
  - HLS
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
        RTMP["✅ RTMP "]
        MPEG-DASH["⏳ MPEG-DASH \n (planned)"]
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
    MC --> MPEG-DASH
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
        Rtmp["Rtmp"]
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

    App --> Core & Cfg & AppSvc & Rtsp & Rtmp & Http
    AppSvc --> Sources & Codec & Telemetry
    Rtsp --> Rtp
    Web --> Shared & Sdk
    Maui --> Shared
```

---

## Установка

.NET на целевой машине не нужен: сервер self-contained, веб-клиент встроен.

- **Windows** - запустить `NtStreamer-<version>-win-x64.msi`; сервер ставится как служба `NtStreamer`.
- **Linux (Debian/Ubuntu)** - `sudo apt install ./NtStreamer_<version>_amd64.deb`; сервер ставится как служба systemd `ntstreamer`.

Веб-интерфейс: `http://<host>:8080`, RTSP: порт `8554`, RTMP: порт `1935`. Существующий конфиг при обновлении не перезаписывается.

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

# Веб-клиент (http://localhost:7255, подключается к серверу на localhost:8080)
dotnet run --project frontend/NtStreamer.Client.Web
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
- [Архитектура и дизайн](docs/3.%20Архитектура%20и%20Дизайн.md)
- [Streaming Core](docs/4.%20Streaming%20Core.md)
- [Телеметрия](docs/5.%20Телеметрия%20метрик.md)
- [Протоколы и форматы](docs/2.%20Протоколы%20и%20форматы%20видеотрансляций.md)
