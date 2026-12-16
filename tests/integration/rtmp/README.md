# RTMP integration check

Проверка собранного сервера живыми клиентами ffmpeg/ffprobe: RTMP-раздача всех
поддерживаемых кодеков, короткий адрес, отказ публикации и RTSP как регрессия.

## Требования

- собранный `src/NtStreamer.App` (`dotnet build NtStreamer.sln`);
- `ffmpeg` и `ffprobe` в `PATH` (сборка с `libx264`, `libx265`, `libvpx-vp9`, `libopus`, `libmp3lame`);
- свободные порты из `server_config.json`: HTTP `18080`, RTSP `18554`, RTMP `19350`.

Имена свойств в конфиге — PascalCase (`"Http"`, `"Port"`), как в существующем
`server_config.json`; значения enum — строчными (`"info"`, `"debug"`), дискриминатор
источников — `"type"`.

## Запуск

```powershell
pwsh tests/integration/rtmp/check.ps1
```

Полезные параметры:

- `-KeepRunning` — не останавливать сервер после проверки (для ручного VLC/ffplay);
- `-WorkDir <path>` — где держать конфиг, медиа и записи (по умолчанию `%TEMP%\ntstreamer-rtmp-it`);
- `-Exe <path>` — другой путь к `NtStreamer.App.exe`.

При первом запуске скрипт сам генерирует тестовые файлы (60 секунд каждый).

## Каналы и ожидаемые кодеки

| Канал | Видео | Аудио | Формат |
|---|---|---|---|
| `movie` | H.264 | AAC | классический FLV |
| `h265aac` | H.265 | AAC | Enhanced RTMP `hvc1` |
| `h265opus` | H.265 | Opus | Enhanced RTMP `hvc1` + `Opus` |
| `h264opus` | H.264 | Opus | классический FLV + Enhanced `Opus` |
| `h264mp3` | H.264 | MP3 | классический FLV |
| `h264alaw` | H.264 | G.711 A-law | классический FLV |
| `vp9opus` | VP9 | Opus | Enhanced RTMP `vp09` + `Opus` |
| `vp9aac` | VP9 | AAC | Enhanced RTMP `vp09` + классический AAC |
| `vp9` | VP9 | — | Enhanced RTMP `vp09` |
| `test` | H.264 (генератор) | — | классический FLV |

## Что проверяется

1. Сервер стартует, в логе есть `RTMP listening` и `RTSP listening`.
2. Для каждого канала `ffprobe` по RTMP видит ожидаемые кодеки.
3. Для каждого канала запись 2 секунд через `-c copy` даёт файл с теми же кодеками.
4. Короткий адрес `rtmp://127.0.0.1:19350/movie` работает.
5. RTMP и RTSP доступны по `localhost` (IPv4 и IPv6).
6. `publish` отклоняется (`does not accept publishing`).
7. `ffprobe rtsp://127.0.0.1:18554/movie` видит H.264 и AAC (регрессия RTSP).
8. В логе сервера нет строк уровня `ERR` и исключений.

## Совместимость клиентов

- **H.264 + AAC/MP3/G.711** — классический FLV; понимают VLC, ffmpeg, mpv, телевизоры.
- **H.265/VP9/Opus** — Enhanced RTMP; понимают ffmpeg, ffplay, mpv и другие E-RTMP-клиенты.
  VLC 3.x Enhanced RTMP не поддерживает (на таких каналах он не покажет поток).

## Ожидаемые предупреждения

- `FileSource ... legacy FilePath (...)` — тестовый конфиг намеренно использует
  прямой путь к файлу вместо медиахранилища.
- `RTMP publish rejected` — это и есть проверка отказа публикации.

## Артефакты

В рабочей папке остаются `server.out.log`, `server.err.log`, `out/*.nut` и сгенерированные
файлы в `media/`.
