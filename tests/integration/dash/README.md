# DASH integration check

`check.ps1` поднимает сервер с файловыми источниками H.264/AAC и H.265/AAC и проверяет:

- наличие `dash` в `/api/v1/channels/movie/playback`;
- динамический `manifest.mpd` с video/audio `AdaptationSet`;
- `ffprobe` и декодирование `ffmpeg` по HTTP URL manifest;
- H.265/AAC;
- `404` для неизвестного `presentationId`.

Запуск из корня репозитория:

```powershell
pwsh tests/integration/dash/check.ps1
```

Нужны `ffmpeg`, `ffprobe` в `PATH` и собранный `src/NtStreamer.App`.
