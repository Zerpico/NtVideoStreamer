// MSE-плеер: играет fMP4-поток из бэкендового WebSocket'а /mse/{path}.
// Первое сообщение — init-сегмент (ftyp+moov), все последующие — фрагменты moof+mdat.
//
// Кодеки читаются разбором боксов прямо здесь, без mp4box.js: из всего парсера нужны
// только avcC/hvcC/mp4a внутри stsd — ради этого тащить 230 КБ зависимости незачем.
// Плюс mp4box.all.js — UMD-бандл, а не ES-модуль, и `import { MP4Box }` из него не работает.

const players = new Map();

// Задержки переподключения по номеру попытки; дальше — последняя из списка.
const RECONNECT_DELAYS = [0, 500, 1000, 2000, 3000];
const MAX_RECONNECT_ATTEMPTS = 5;

// Насколько позволяем отстать от живого края, прежде чем прыгнуть к нему (сек).
const LIVE_EDGE_TOLERANCE = 3;
// Сколько секунд буфера держим позади позиции воспроизведения.
const BUFFER_KEEP = 10;

/* ─────────────────────────── разбор ISO-BMFF ─────────────────────────── */

function readBoxes(view, start, end) {
    const boxes = [];
    let offset = start;
    while (offset + 8 <= end) {
        const size = view.getUint32(offset);
        if (size < 8) break;
        const type = String.fromCharCode(
            view.getUint8(offset + 4), view.getUint8(offset + 5),
            view.getUint8(offset + 6), view.getUint8(offset + 7));
        boxes.push({ type, bodyStart: offset + 8, end: offset + size });
        offset += size;
    }
    return boxes;
}

function findBoxPath(view, root, path) {
    let boxes = readBoxes(view, root.bodyStart, root.end);
    let box = null;
    for (const type of path) {
        box = boxes.find(b => b.type === type);
        if (!box) return null;
        boxes = readBoxes(view, box.bodyStart, box.end);
    }
    return box;
}

// 4CC sample-entry, которые встречаются, но не воспроизводятся браузером через fMP4+MSE.
// Нужны только для понятной диагностики (человекочитаемое имя кодека).
const UNSUPPORTED_ENTRIES = {
    mp4v: 'MPEG-2/MPEG-4 Part 2 (mp4v)',
    vp08: 'VP8',
    mjpa: 'Motion JPEG',
    mjpg: 'Motion JPEG',
    vvc1: 'H.266/VVC',
    vvi1: 'H.266/VVC'
};

// Разбор hvcC (ISO/IEC 14496-15 §8.3.3.1) в codec-строку RFC 6381.
// Формат: hvc1.<space><profile_idc>.<compat>.<tier><level>.<constraint_bytes>
function buildHevcCodecString(view, hvcCBodyStart, sampleEntryType) {
    const b = hvcCBodyStart;
    const b1 = view.getUint8(b + 1);
    const profileSpace = (b1 >> 6) & 0x03;        // general_profile_space
    const tierFlag = (b1 >> 5) & 0x01;            // general_tier_flag
    const profileIdc = b1 & 0x1F;                 // general_profile_idc

    // general_profile_compatibility_flags(32) — в строке пишется как hex с обратным
    // порядком бит и обрезанием старших нулей.
    let compat = 0;
    for (let i = 0; i < 4; i++)
        compat = (compat << 8) | view.getUint8(b + 2 + i);
    let compatReversed = 0;
    for (let i = 0; i < 32; i++)
        compatReversed = (compatReversed << 1) | ((compat >>> i) & 1);
    const compatHex = (compatReversed >>> 0).toString(16);

    const levelIdc = view.getUint8(b + 12);       // general_level_idc

    // general_constraint_indicator_flags(48) = bytes 6..11. В строку идут только
    // ненулевые байты (старшие), каждый — 2 hex-цифры через точку.
    const constraintBytes = [];
    for (let i = 0; i < 6; i++)
        constraintBytes.push(view.getUint8(b + 6 + i));
    while (constraintBytes.length > 0 && constraintBytes[constraintBytes.length - 1] === 0)
        constraintBytes.pop();
    const hex2 = n => n.toString(16).toUpperCase().padStart(2, '0');
    const constraintPart = constraintBytes.map(hex2).join('.');

    const spacePrefix = profileSpace === 0 ? '' : String.fromCharCode(64 + profileSpace); // A/B/C
    const tier = tierFlag === 0 ? 'L' : 'H';

    let s = `${sampleEntryType}.${spacePrefix}${profileIdc}.${compatHex}.${tier}${levelIdc}`;
    if (constraintPart)
        s += `.${constraintPart}`;
    return s;
}

// profile/level берём из avcC/hvcC/vpcC самого потока, а не хардкодим: несовпадение с
// реальным содержимым — это исключение из addSourceBuffer.
// Возвращает { codecs, unsupported, hasVideo }:
//  codecs     — RFC6381 codec-строки, найденные в init-сегменте;
//  unsupported— человекочитаемые имена sample-entry, которые браузер не играет через fMP4;
//  hasVideo   — есть ли в init-сегменте видео sample-entry (для режима Audio Only).
function detectCodecs(initSegment) {
    const view = new DataView(initSegment.buffer, initSegment.byteOffset, initSegment.byteLength);
    const moov = readBoxes(view, 0, initSegment.byteLength).find(b => b.type === 'moov');
    if (!moov) return { codecs: [], unsupported: [], hasVideo: false };

    const codecs = [];
    const unsupported = [];
    let hasVideo = false;
    for (const trak of readBoxes(view, moov.bodyStart, moov.end).filter(b => b.type === 'trak')) {
        const stsd = findBoxPath(view, trak, ['mdia', 'minf', 'stbl', 'stsd']);
        if (!stsd) continue;
        // Тело stsd: version+flags (4) + entry_count (4), дальше обычные боксы sample entry.
        for (const entry of readBoxes(view, stsd.bodyStart + 8, stsd.end)) {
            if (entry.type === 'avc1' || entry.type === 'avc3') {
                hasVideo = true;
                // 78 байт VisualSampleEntry до вложенных боксов.
                const avcC = readBoxes(view, entry.bodyStart + 78, entry.end).find(b => b.type === 'avcC');
                if (avcC) {
                    const hex = n => n.toString(16).padStart(2, '0');
                    codecs.push(`${entry.type}.${hex(view.getUint8(avcC.bodyStart + 1))}` +
                        `${hex(view.getUint8(avcC.bodyStart + 2))}${hex(view.getUint8(avcC.bodyStart + 3))}`);
                }
            } else if (entry.type === 'hev1' || entry.type === 'hvc1') {
                hasVideo = true;
                // profile/tier/level читаем из hvcC, а не хардкодим: иначе addSourceBuffer
                // отклоняет поток, чей реальный профиль отличается.
                const hvcC = readBoxes(view, entry.bodyStart + 78, entry.end).find(b => b.type === 'hvcC');
                if (hvcC) {
                    codecs.push(buildHevcCodecString(view, hvcC.bodyStart, entry.type));
                }
            } else if (entry.type === 'vp09') {
                hasVideo = true;
                // VP9 в fMP4 (MSE есть только в Chrome): профиль/битность берём из vpcC.
                // Chrome не принимает «сырой» vp09 — строка обязана быть полной RFC6381.
                const vpcC = readBoxes(view, entry.bodyStart + 78, entry.end).find(b => b.type === 'vpcC');
                if (vpcC) {
                    const hex = n => n.toString(16).padStart(2, '0');
                    const profile = view.getUint8(vpcC.bodyStart + 4);
                    const level = view.getUint8(vpcC.bodyStart + 5);
                    const bitDepth = view.getUint8(vpcC.bodyStart + 6) >> 4;
                    codecs.push(`vp09.${hex(profile)}.${hex(level)}.${hex(bitDepth)}`);
                }
            } else if (entry.type === 'mp4a') {
                codecs.push('mp4a.40.2');
            } else if (entry.type === 'Opus') {
                // Opus в MP4: sample entry 4CC — 'Opus', а RFC 6381 codec-строка — 'opus'.
                // dOps-бокс уже присутствует в init-сегменте, отдельно его читать не нужно.
                codecs.push('opus');
            } else if (UNSUPPORTED_ENTRIES[entry.type]) {
                if (entry.type !== 'mp4a' && entry.type !== 'Opus')
                    hasVideo = true; // неподдерживаемый видеокодек всё же присутствует
                unsupported.push(UNSUPPORTED_ENTRIES[entry.type]);
            }
        }
    }
    return { codecs, unsupported, hasVideo };
}

/* ─────────────────────────── связь с Blazor ─────────────────────────── */

function reportState(config, state) {
    config.dotNetRef?.invokeMethodAsync('OnConnectionStateChanged', state).catch(() => { });
}

function reportError(config, message) {
    console.warn(`[MSE ${config.videoElementId}] ${message}`);
    config.dotNetRef?.invokeMethodAsync('OnServerError', message).catch(() => { });
}

// Сервер сообщил, что не умеет муксить кодек(и) канала в fMP4.
function reportBackendUnsupported(config, reason, codecs) {
    console.warn(`[MSE ${config.videoElementId}] backend unsupported: ${reason}`);
    config.dotNetRef?.invokeMethodAsync('OnUnsupported', reason || '', codecs || []).catch(() => { });
}

// Init-сегмент валиден, но этот браузер не умеет играть предложенные кодеки.
function reportBrowserUnsupported(config, codecs) {
    console.warn(`[MSE ${config.videoElementId}] browser unsupported: ${codecs.join(', ')}`);
    config.dotNetRef?.invokeMethodAsync('OnBrowserUnsupported', codecs || []).catch(() => { });
}

// В init-сегменте только аудио — видео показать нечего.
function reportAudioOnly(config) {
    config.dotNetRef?.invokeMethodAsync('OnAudioOnly').catch(() => { });
}

// Терминальная остановка соединения без попыток переподключения (причина финальная:
// кодек не поддерживается сервером или браузером).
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

export function start(videoElementId, channelPath, wsUrl, dotNetRef) {
    stop(videoElementId);

    const videoElement = document.getElementById(videoElementId);
    if (!videoElement) {
        console.error(`[MSE] Видео-элемент ${videoElementId} не найден`);
        dotNetRef?.invokeMethodAsync('OnServerError', 'Видео-элемент не найден').catch(() => { });
        return;
    }

    const config = {
        videoElementId, channelPath, wsUrl, dotNetRef, videoElement,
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

    console.log(`[MSE ${config.videoElementId}] Подключение к ${config.wsUrl}`);
    reportState(config, 'connecting');
    releaseMedia(config);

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

    // Управляющие сообщения приходят текстовым фреймом (JSON), медиа — бинарным.
    // Текстовый фрейм в event.data — строка; бинарный — ArrayBuffer (binaryType).
    if (typeof event.data === 'string') {
        handleControlMessage(config, event.data);
        return;
    }

    const chunk = new Uint8Array(event.data);
    if (!config.sourceBuffer && !createSourceBuffer(config, chunk)) return;

    config.queue.push(chunk);
    flush(config);
}

// Управляющее сообщение сервера. Единственный случай — сервер не умеет муксить кодек
// канала в fMP4: показываем причину и завершаем соединение без переподключения.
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

function createSourceBuffer(config, initSegment) {
    const { codecs, unsupported, hasVideo } = detectCodecs(initSegment);
    if (codecs.length === 0) {
        // Валидный init без единого игрбельного кодека — сюда попадаем крайне редко
        // (например, битый сегмент). Причину «сервер не умеет fMP4» присылает сервер
        // отдельным сообщением, поэтому здесь это именно диагностика.
        reportError(config, unsupported.length > 0
            ? `Кодек ${unsupported.join(', ')} не воспроизводится в браузере через fMP4`
            : 'Не удалось определить кодеки из init-сегмента');
        terminate(config, 'unsupported');
        return false;
    }

    // Буфер объявляем СО ВСЕМИ треками init-сегмента (видео + аудио): если объявить
    // только видео, appendBuffer упадёт на moov с лишним треком.
    const mime = `video/mp4; codecs="${codecs.join(', ')}"`;
    if (!MediaSource.isTypeSupported(mime)) {
        // Достоверно знает только браузер — прерываем без переподключения.
        reportBrowserUnsupported(config, codecs);
        terminate(config, 'unsupported');
        return false;
    }

    // В init-сегменте нет видео — играем звук и сообщаем режим Audio Only.
    if (!hasVideo)
        reportAudioOnly(config);

    try {
        config.sourceBuffer = config.mediaSource.addSourceBuffer(mime);
    } catch (err) {
        reportError(config, `addSourceBuffer(${mime}): ${err}`);
        return false;
    }

    // 'segments' — времена берутся из tfdt фрагментов, которые пишет наш мьюксер.
    config.sourceBuffer.mode = 'segments';
    config.sourceBuffer.addEventListener('updateend', () => onUpdateEnd(config));
    console.log(`[MSE ${config.videoElementId}] MediaSource открыт: ${mime}`);
    return true;
}

function flush(config) {
    const sb = config.sourceBuffer;
    if (config.stopped || !sb || sb.updating || config.queue.length === 0) return;

    let data;
    if (config.queue.length === 1) {
        data = config.queue.shift();
    } else {
        // Пока предыдущий append «варился», накопилось несколько фрагментов — склеиваем
        // в один буфер, это дешевле, чем по вызову на фрагмент.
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
        // InvalidStateError обычно означает, что SourceBuffer уже удалён из MediaSource
        // (поток закрылся или сменился канал) — переподключимся, а не спамим сырой ошибкой.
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
    else if (el.webkitEnterFullscreen) el.webkitEnterFullscreen(); // iOS Safari
}
