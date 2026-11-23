# NtStreamer Demo Web

Простой view-only SPA: React + TypeScript + Fluent UI. Требуется Node.js 20.19+ или 22.12+.

## Разработка

```powershell
cd frontend/NtStreamer.Demo.Web
npm ci
npm run dev
```

Открыть http://localhost:7256. Сервер NtStreamer должен работать на http://localhost:8080.
Vite проксирует `/api`, `/hubs` (включая SignalR WebSocket) и `/mse` (WebSocket-видео).
Если порт 7256 занят, запуск завершится ошибкой. В коде нет отдельного адреса backend: все запросы same-origin.

## Production

```powershell
npm run build
```

Содержимое `dist/` размещается в web root сервера NtStreamer вместо существующего веб-клиента.
Сервер уже поддерживает статические файлы и `index.html`. Это альтернативный фронтенд:
сборка сама не заменяет текущий клиент и не меняет его pipeline публикации.
Node.js и Vite на production-сервере не нужны. API, SignalR и видео используют origin страницы.

Метрики: `/hubs/metrics/channels`, `SubscribeDetail`, интервал `00:00:04`, `includeSubscribers: false`.
Число зрителей — сумма `subscribersByProtocol`, а не количество SignalR-соединений.
Плеер использует предлагаемые сервером MSE/WebSocket-варианты и пробует следующий контейнер при ошибке.
Поддержка кодеков зависит от браузера. Видео стартует без звука из-за ограничений autoplay;
звук включается штатными элементами плеера. В интерфейсе нет административных операций;
это не заменяет серверное разграничение доступа к API.
