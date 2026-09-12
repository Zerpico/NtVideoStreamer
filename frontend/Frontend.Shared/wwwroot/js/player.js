// Единый MSE-плеер: играет живой поток из бэкендового WebSocket'а /mse/{container}/{path}.
//
// Протокол:
//   1) сервер шлёт текстовым фреймом управляющее сообщение:
//        { type:"ready", container, mime }          — готов отдавать, MIME уже посчитан сервером;
//        { type:"unsupported", reason, codecs }     — сервер не умеет этот контейнер для канала;
//   2) далее идут бинарные фреймы: init-сегмент, затем фрагменты/кластеры.
//
// Клиент не разбирает init-сегмент и не знает про кодеки: MIME приходит с сервера.
// Единственное, что решает клиент — умеет ли его браузер играть этот MIME
// (MediaSource.isTypeSupported); если точная codec-строка не поддержана — обрывает
// соединение и сообщает причину. «Голый» MIME без codecs= — не приговор: переподключение.

const players = new Map();

const RECONNECT_DELAYS = [0, 500, 1000, 2000, 3000];
const MAX_RECONNECT_ATTEMPTS = 5;
// Насколько позволяем отстать от живого края, прежде чем прыгнуть к нему (сек).
const LIVE_EDGE_TOLERANCE = 3;
// Сколько секунд буфера держим позади позиции воспроизведения.
const BUFFER_KEEP = 10;

/* ─────────────────────────── связь с Blazor ─────────────────────────── */

// Тег поколения потока: Blazor инкрементирует его на каждый запуск кандидата
function reportState(config, state) {
    config.dotNetRef?.invokeMethodAsync('OnConnectionStateChanged', state, config.generation).catch(() => { });
}

function reportError(config, message) {
    console.warn(`[MSE ${config.videoElementId}] ${message}`);
    config.dotNetRef?.invokeMethodAsync('OnServerError', message, config.generation).catch(() => { });
}

// Сервер не умеет отдать канал в этом контейнере.
function reportServerUnsupported(config, reason, codecs) {
    console.warn(`[MSE ${config.videoElementId}] server unsupported: ${reason}`);
    config.dotNetRef?.invokeMethodAsync('OnUnsupported', reason || '', codecs || [], config.generation).catch(() => { });
}

// Браузер не умеет играть предложенный сервером MIME.
function reportBrowserUnsupported(config, mime) {
    console.warn(`[MSE ${config.videoElementId}] browser unsupported: ${mime}`);
    config.dotNetRef?.invokeMethodAsync('OnBrowserUnsupported', [mime], config.generation).catch(() => { });
}

function reportAudioOnly(config) {
    config.dotNetRef?.invokeMethodAsync('OnAudioOnly', config.generation).catch(() => { });
}

// Терминальная остановка без переподключения: причина финальная.
function terminate(config, state) {
    config.stopped = true;
    if (config.reconnectTimer) {
        clearTimeout(config.reconnectTimer);
        config.reconnectTimer = null;
    }
    closeSocket(config);
    releaseMedia(config);
    if (state) reportState(config, state);
}

// Закрыть текущее соединение и снять обработчик, обязательно перед любым переподключением
function closeSocket(config) {
    if (!config.ws) return;
    try {
        config.ws.onopen = config.ws.onclose = config.ws.onerror = config.ws.onmessage = null;
        config.ws.close();
    } catch { }
    config.ws = null;
}

/* ─────────────────────────── жизненный цикл ─────────────────────────── */

export function start(videoElementId, wsUrl, dotNetRef, generation) {
    stop(videoElementId);

    const videoElement = document.getElementById(videoElementId);
    if (!videoElement) {
        console.error(`[MSE] Видео-элемент ${videoElementId} не найден`);
        dotNetRef?.invokeMethodAsync('OnServerError', 'Видео-элемент не найден', generation).catch(() => { });
        return;
    }

    const config = {
        videoElementId, wsUrl, dotNetRef, videoElement, generation,
        ws: null,
        mediaSource: null,
        sourceBuffer: null,
        objectUrl: null,
        mime: null,
        queue: [],
        stopped: false,
        reconnectAttempts: 0,
        reconnectTimer: null
    };

    players.set(videoElementId, config);
    connect(config);
}

function connect(config) {
    if (config.stopped) return;

    console.log(`[MSE ${config.videoElementId}] Подключение к ${config.wsUrl}`);
    reportState(config, 'connecting');
    closeSocket(config);
    releaseMedia(config);
    config.mime = null;

    // MediaSource поднимаем ДО сокета и ждём sourceopen: иначе первый пришедший
    // init-сегмент некуда положить (addSourceBuffer до открытия бросает исключение).
    config.mediaSource = new MediaSource();
    config.objectUrl = URL.createObjectURL(config.mediaSource);
    config.videoElement.src = config.objectUrl;
    config.mediaSource.addEventListener('sourceopen', () => openSocket(config), { once: true });
}

function openSocket(config) {
    if (config.stopped) return;
    try {
        const ws = new WebSocket(config.wsUrl);
        ws.binaryType = 'arraybuffer';
        ws.onopen = () => {
            config.reconnectAttempts = 0;
            reportState(config, 'connected');
        };
        ws.onmessage = event => handleMessage(config, event);
        ws.onerror = () => reportError(config, 'Ошибка WebSocket-соединения');
        ws.onclose = event => handleClose(config, event);
        config.ws = ws;
    } catch (err) {
        reportError(config, `Не удалось открыть WebSocket: ${err}`);
        scheduleReconnect(config);
    }
}

function handleClose(config, event) {
    if (config.stopped) return;
    console.log(`[MSE ${config.videoElementId}] Соединение закрыто: ${event.code}`);
    config.ws = null;
    reportState(config, 'disconnected');
    scheduleReconnect(config);
}

function scheduleReconnect(config) {
    if (config.stopped || config.reconnectTimer) return;

    // Рвём соединение сразу: пока ждём таймер, старый сокет не должен слать кадры.
    closeSocket(config);

    if (config.reconnectAttempts >= MAX_RECONNECT_ATTEMPTS) {
        reportState(config, 'failed');
        return;
    }

    const delay = RECONNECT_DELAYS[Math.min(config.reconnectAttempts, RECONNECT_DELAYS.length - 1)];
    config.reconnectAttempts++;
    reportState(config, 'reconnecting');

    config.reconnectTimer = setTimeout(() => {
        config.reconnectTimer = null;
        connect(config);
    }, delay);
}

/* ─────────────────────────── приём потока ─────────────────────────── */

function handleMessage(config, event) {
    if (config.stopped) return;

    // Пока ждём переподключения, кадры старого (уже закрытого) сокета не принимаем.
    if (config.reconnectTimer) return;

    // Текстовый фрейм — управляющее сообщение; бинарный — медиа.
    if (typeof event.data === 'string') {
        handleControlMessage(config, event.data);
        return;
    }

    const chunk = new Uint8Array(event.data);
    if (!config.sourceBuffer && !createSourceBuffer(config)) return;

    config.queue.push(chunk);
    flush(config);
}

function handleControlMessage(config, text) {
    let msg;
    try {
        msg = JSON.parse(text);
    } catch {
        return;
    }
    if (!msg) return;

    if (msg.type === 'unsupported') {
        const codecs = Array.isArray(msg.codecs) ? msg.codecs : [];
        reportServerUnsupported(config, msg.reason || '', codecs);
        terminate(config, 'unsupported');
        return;
    }

    if (msg.type === 'ready') {
        // MIME посчитан сервером (точная RFC 6381 codec-строка).
        config.mime = msg.mime || null;
    }
}

function createSourceBuffer(config) {
    const mime = config.mime;
    if (!mime) {
        // ready ещё не пришёл (обычно — догоняющие кадры старого сокета) — тихо игнорируем.
        return false;
    }

    if (!MediaSource.isTypeSupported(mime)) {
        if (/codecs="/i.test(mime)) {
            // Достоверно знает только браузер — точная строка не поддержана, прерываем.
            reportBrowserUnsupported(config, mime);
            terminate(config, 'unsupported');
        } else {
            // «Голый» MIME без codec-строки — не приговор: сервер мог не успеть
            // разобрать конфигурацию трека. Переподключаемся с бэк-оффом.
            reportError(config, `${mime} не поддержан без codec-строки, переподключение…`);
            closeSocket(config);
            releaseMedia(config);
            scheduleReconnect(config);
        }
        return false;
    }

    // Нет видео-кодека в MIME — играем звук и сообщаем режим Audio Only.
    if (!hasVideoCodec(mime))
        reportAudioOnly(config);

    try {
        config.sourceBuffer = config.mediaSource.addSourceBuffer(mime);
    } catch (err) {
        reportError(config, `addSourceBuffer(${mime}): ${err}`);
        return false;
    }

    // 'segments' — времена берутся из самих сегментов (tfdt у fMP4, Cluster Timecode у WebM).
    config.sourceBuffer.mode = 'segments';
    config.sourceBuffer.addEventListener('updateend', () => onUpdateEnd(config));
    console.log(`[MSE ${config.videoElementId}] MediaSource открыт: ${mime}`);
    return true;
}

// Видео-кодеки в codec-строке: avc1/avc3 (H.264), hev1/hvc1 (HEVC), vp8/vp9/vp09, av01.
function hasVideoCodec(mime) {
    return /(avc1|avc3|hev1|hvc1|vp8|vp9|vp09|av01)/i.test(mime);
}

function flush(config) {
    const sb = config.sourceBuffer;
    if (config.stopped || !sb || sb.updating || config.queue.length === 0) return;

    let data;
    if (config.queue.length === 1) {
        data = config.queue.shift();
    } else {
        // Пока предыдущий append «варился», накопилось несколько чанков — склеиваем
        // в один буфер, это дешевле, чем по вызову на чанк.
        const total = config.queue.reduce((sum, c) => sum + c.byteLength, 0);
        data = new Uint8Array(total);
        let offset = 0;
        for (const c of config.queue) {
            data.set(c, offset);
            offset += c.byteLength;
        }
        config.queue.length = 0;
    }

    try {
        sb.appendBuffer(data);
    } catch (err) {
        // InvalidStateError означает, что SourceBuffer уже отсоединён от MediaSource
        // (поток закрылся или сменился канал) — переподключимся
        if (err && err.name === 'InvalidStateError') {
            reportBrowserUnsupported(config, config.mime || '');
            terminate(config, 'unsupported');
            return;
        }
        reportError(config, `appendBuffer: ${err}`);
    }
}

function onUpdateEnd(config) {
    if (config.stopped) return;
    keepAtLiveEdge(config);
    flush(config);
}

/// Живой поток: держим позицию у правого края буфера и подчищаем хвост,
/// иначе за часы работы буфер вырастает, а задержка накапливается.
function keepAtLiveEdge(config) {
    const video = config.videoElement;
    const sb = config.sourceBuffer;
    const buffered = video.buffered;
    if (!buffered.length) return;

    const start = buffered.start(0);
    const end = buffered.end(buffered.length - 1);
    let pos = video.currentTime;

    if (pos < start || pos > end) {
        pos = start;
        video.currentTime = pos;
    } else if (end - pos > LIVE_EDGE_TOLERANCE) {
        pos = end;
        video.currentTime = pos;
    }

    if (!sb.updating && pos - start > BUFFER_KEEP) {
        try { sb.remove(start, pos - LIVE_EDGE_TOLERANCE); } catch { }
    }

    if (video.paused && video.readyState >= 2) {
        video.play().catch(err => console.warn(`[MSE ${config.videoElementId}] Автозапуск не удался:`, err));
    }
}

/* ─────────────────────────── остановка ─────────────────────────── */

function releaseMedia(config) {
    config.queue.length = 0;
    config.sourceBuffer = null;

    if (config.mediaSource) {
        if (config.mediaSource.readyState === 'open') {
            try { config.mediaSource.endOfStream(); } catch { }
        }
        config.mediaSource = null;
    }

    if (config.objectUrl) {
        URL.revokeObjectURL(config.objectUrl);
        config.objectUrl = null;
    }
}

export function stop(videoElementId) {
    const config = players.get(videoElementId);
    if (!config) return;

    console.log(`[MSE ${videoElementId}] Остановка плеера`);
    config.stopped = true;

    if (config.reconnectTimer) {
        clearTimeout(config.reconnectTimer);
        config.reconnectTimer = null;
    }

    closeSocket(config);

    releaseMedia(config);

    try {
        config.videoElement.removeAttribute('src');
        config.videoElement.load();
    } catch { }

    players.delete(videoElementId);
}

export function setMuted(videoElementId, muted) {
    const config = players.get(videoElementId);
    if (config) config.videoElement.muted = muted;
}

// Проба поддержки MIME для выбора варианта доставки до подключения.
export function isTypeSupported(mime) {
    try {
        return typeof MediaSource !== 'undefined' && MediaSource.isTypeSupported(mime);
    } catch {
        return false;
    }
}

export function requestFullscreen(videoElementId) {
    const config = players.get(videoElementId);
    if (!config) return;

    const el = config.videoElement;
    if (el.requestFullscreen) el.requestFullscreen();
    else if (el.webkitRequestFullscreen) el.webkitRequestFullscreen();
    else if (el.webkitEnterFullscreen) el.webkitEnterFullscreen(); // iOS Safari
}
