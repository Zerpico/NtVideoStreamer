// WebM MSE-плеер: играет живой WebM-поток из бэкендового WebSocket'а /mse-webm/{path}.
// Первое бинарное сообщение — init-сегмент (EBML Header + Segment + Info + Tracks),
// далее — Cluster'ы. В отличие от fMP4, codec-строку не парсим из init-сегмента:
// она приходит из Blazor (по CodecType треков), т.к. WebM codec-строки простые (vp8/vp9/opus/vorbis).

const players = new Map();

const RECONNECT_DELAYS = [0, 500, 1000, 2000, 3000];
const MAX_RECONNECT_ATTEMPTS = 5;
const LIVE_EDGE_TOLERANCE = 3;
const BUFFER_KEEP = 10;

/* ─────────────────────────── связь с Blazor ─────────────────────────── */

function reportState(config, state) {
    config.dotNetRef?.invokeMethodAsync('OnConnectionStateChanged', state).catch(() => { });
}

function reportError(config, message) {
    console.warn(`[WebM ${config.videoElementId}] ${message}`);
    config.dotNetRef?.invokeMethodAsync('OnServerError', message).catch(() => { });
}

// Сервер не умеет муксить кодек(и) канала в WebM.
function reportBackendUnsupported(config, reason, codecs) {
    console.warn(`[WebM ${config.videoElementId}] backend unsupported: ${reason}`);
    config.dotNetRef?.invokeMethodAsync('OnUnsupported', reason || '', codecs || []).catch(() => { });
}

// Браузер не умеет играть предложенный WebM mime.
function reportBrowserUnsupported(config, codecs) {
    console.warn(`[WebM ${config.videoElementId}] browser unsupported: ${codecs.join(', ')}`);
    config.dotNetRef?.invokeMethodAsync('OnBrowserUnsupported', codecs || []).catch(() => { });
}

function reportAudioOnly(config) {
    config.dotNetRef?.invokeMethodAsync('OnAudioOnly').catch(() => { });
}

function terminate(config, state) {
    config.stopped = true;
    if (config.reconnectTimer) {
        clearTimeout(config.reconnectTimer);
        config.reconnectTimer = null;
    }
    if (config.ws) {
        config.ws.onopen = config.ws.onclose = config.ws.onerror = config.ws.onmessage = null;
        try { config.ws.close(); } catch { }
        config.ws = null;
    }
    releaseMedia(config);
    if (state) reportState(config, state);
}

/* ─────────────────────────── жизненный цикл ─────────────────────────── */

// mimeType, например: video/webm; codecs="vp9,opus"
export function start(videoElementId, channelPath, wsUrl, mimeType, hasVideo, dotNetRef) {
    stop(videoElementId);

    const videoElement = document.getElementById(videoElementId);
    if (!videoElement) {
        console.error(`[WebM] Видео-элемент ${videoElementId} не найден`);
        dotNetRef?.invokeMethodAsync('OnServerError', 'Видео-элемент не найден').catch(() => { });
        return;
    }

    const config = {
        videoElementId, channelPath, wsUrl, mimeType, hasVideo, dotNetRef, videoElement,
        ws: null,
        mediaSource: null,
        sourceBuffer: null,
        objectUrl: null,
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

    console.log(`[WebM ${config.videoElementId}] Подключение к ${config.wsUrl}`);
    reportState(config, 'connecting');
    releaseMedia(config);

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
    console.log(`[WebM ${config.videoElementId}] Соединение закрыто: ${event.code}`);
    config.ws = null;
    reportState(config, 'disconnected');
    scheduleReconnect(config);
}

function scheduleReconnect(config) {
    if (config.stopped || config.reconnectTimer) return;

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

    // Текстовый фрейм — управляющее сообщение; бинарный — WebM init/cluster.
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
    if (!msg || msg.type !== 'unsupported') return;

    const codecs = Array.isArray(msg.codecs) ? msg.codecs : [];
    reportBackendUnsupported(config, msg.reason || '', codecs);
    terminate(config, 'unsupported');
}

function createSourceBuffer(config) {
    const mime = config.mimeType;
    if (!mime || !MediaSource.isTypeSupported(mime)) {
        // Достоверно знает только браузер — прерываем без переподключения.
        reportBrowserUnsupported(config, [mime || 'webm']);
        terminate(config, 'unsupported');
        return false;
    }

    // Только аудио (в канале нет видео) — сообщаем режим Audio Only.
    if (!config.hasVideo)
        reportAudioOnly(config);

    try {
        config.sourceBuffer = config.mediaSource.addSourceBuffer(mime);
    } catch (err) {
        reportError(config, `addSourceBuffer(${mime}): ${err}`);
        return false;
    }

    // 'segments' — браузер берёт времена из Cluster Timecode/SimpleBlock (наш муксер их
    // проставляет абсолютными), что позволяет keepAtLiveEdge сразу прыгнуть к живому краю.
    config.sourceBuffer.mode = 'segments';
    config.sourceBuffer.addEventListener('updateend', () => onUpdateEnd(config));
    console.log(`[WebM ${config.videoElementId}] MediaSource открыт: ${mime}`);
    return true;
}

function flush(config) {
    const sb = config.sourceBuffer;
    if (config.stopped || !sb || sb.updating || config.queue.length === 0) return;

    let data;
    if (config.queue.length === 1) {
        data = config.queue.shift();
    } else {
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
        if (err && err.name === 'InvalidStateError') {
            reportError(config, 'Поток прерван (SourceBuffer недоступен), переподключение…');
            releaseMedia(config);
            scheduleReconnect(config);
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
        video.play().catch(err => console.warn(`[WebM ${config.videoElementId}] Автозапуск не удался:`, err));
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

    console.log(`[WebM ${videoElementId}] Остановка плеера`);
    config.stopped = true;

    if (config.reconnectTimer) {
        clearTimeout(config.reconnectTimer);
        config.reconnectTimer = null;
    }

    if (config.ws) {
        config.ws.onopen = config.ws.onclose = config.ws.onerror = config.ws.onmessage = null;
        try { config.ws.close(); } catch { }
        config.ws = null;
    }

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

export function requestFullscreen(videoElementId) {
    const config = players.get(videoElementId);
    if (!config) return;

    const el = config.videoElement;
    if (el.requestFullscreen) el.requestFullscreen();
    else if (el.webkitRequestFullscreen) el.webkitRequestFullscreen();
    else if (el.webkitEnterFullscreen) el.webkitEnterFullscreen();
}
