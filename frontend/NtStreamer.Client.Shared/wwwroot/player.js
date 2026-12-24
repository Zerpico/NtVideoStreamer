const sessions = new WeakMap();
const MAX_RETRIES = 5;
const MAX_QUEUE_BYTES = 32 * 1024 * 1024;
const TARGET_LEAD = 0.8;
const MAX_LEAD = 8;

function supportedTracks(tracks, mime) {
    if (!tracks.length || typeof MediaSource === "undefined") return false;
    // Unknown hints cannot be probed client-side; allow a trial and validate the
    // exact codec string from the server's `ready` message before opening MSE.
    if (tracks.some(track => !track.codecHint)) return true;
    const codecs = tracks.map(track => track.codecHint).filter(Boolean);
    const type = codecs.length ? `${mime}; codecs="${codecs.join(",")}"` : mime;
    try { return MediaSource.isTypeSupported(type); }
    catch { return false; }
}

function makeCandidates(options) {
    if (typeof MediaSource === "undefined") return [];
    const result = [];
    const seen = new Set();
    for (const option of options ?? []) {
        if (!option.id?.startsWith("mse-") || option.transport !== "Ws") continue;
        const mime = option.container?.toLowerCase() === "webm" ? "video/webm" : "video/mp4";
        const tracks = (option.tracks ?? []).filter(track => track.mediaType === "Video" || track.mediaType === "Audio");
        const usable = tracks.filter(track => supportedTracks([track], mime));
        const video = usable.filter(track => track.mediaType === "Video");
        const audio = usable.filter(track => track.mediaType === "Audio");
        const variants = [usable, ...video.flatMap(v => audio.map(a => [v, a])), ...video.map(v => [v]), ...audio.map(a => [a])];
        const selections = new Set();
        for (const variant of variants) {
            if (!variant.length || !supportedTracks(variant, mime)) continue;
            const indices = variant.map(track => track.index);
            const key = indices.join(",");
            if (selections.has(key)) continue;
            selections.add(key);
            const path = `${option.path}${option.path.includes("?") ? "&" : "?"}tracks=${encodeURIComponent(key)}`;
            const hasVideo = variant.some(track => track.mediaType === "Video");
            const hasAudio = variant.some(track => track.mediaType === "Audio");
            const candidateKey = `${path}|${mime}`;
            if (seen.has(candidateKey)) continue;
            seen.add(candidateKey);
            result.push({ path, mime, hasVideo, hasAudio, score: (hasVideo ? 100 : 0) + (hasAudio ? 10 : 0) + variant.length });
        }
    }
    return result.sort((a, b) => b.score - a.score);
}

function isFullscreen(container) {
    return document.fullscreenElement === container || container.classList.contains("player-pseudo-fullscreen");
}

function setPseudoFullscreen(container, enabled) {
    container.classList.toggle("player-pseudo-fullscreen", enabled);
    document.documentElement.classList.toggle("player-fullscreen-locked", enabled);
}

function publish(session) {
    session.callback.invokeMethodAsync(
        "OnPlayerState",
        session.status,
        session.error,
        session.audioState,
        session.videoState,
        session.video.muted,
        session.video.volume,
        isFullscreen(session.container)
    ).catch(() => {});
}

function setStatus(session, status, error = null) {
    session.status = status;
    session.error = error;
    session.container.classList.add("controls-visible");
    publish(session);
    if (status.includes("Ошибка")) clearTimeout(session.hideTimer);
    else scheduleHide(session);
}

function setMediaState(session, candidate = null) {
    session.audioState = !session.channelHasAudio ? "none" : candidate?.hasAudio ? "available" : "unsupported";
    session.videoState = !session.channelHasVideo ? "none" : candidate?.hasVideo ? "available" : "unsupported";
    publish(session);
}

function scheduleHide(session) {
    clearTimeout(session.hideTimer);
    if (session.status.includes("Ошибка") || session.container.matches(":hover") || session.container.contains(document.activeElement)) return;
    session.hideTimer = setTimeout(() => {
        if (!session.status.includes("Ошибка") && !session.container.matches(":hover") && !session.container.contains(document.activeElement))
            session.container.classList.remove("controls-visible");
    }, 3000);
}

function clearTransport(session) {
    ++session.generation;
    clearTimeout(session.connectionTimer);
    clearTimeout(session.retryTimer);
    clearTimeout(session.bufferTimer);
    clearTimeout(session.inactivityTimer);
    session.connectionTimer = null;
    session.retryTimer = null;
    session.bufferTimer = null;
    session.inactivityTimer = null;
    if (session.socket) {
        session.socket.onopen = null;
        session.socket.onmessage = null;
        session.socket.onerror = null;
        session.socket.onclose = null;
        try { session.socket.close(); } catch { }
        session.socket = null;
    }
    session.sourceBuffer = null;
    session.mediaSource = null;
    session.queue = [];
    session.queueBytes = 0;
    session.video.pause();
    session.video.playbackRate = 1;
    session.video.removeAttribute("src");
    session.video.load();
    if (session.objectUrl) URL.revokeObjectURL(session.objectUrl);
    session.objectUrl = null;
    session.started = false;
}

function terminalError(session, message) {
    clearTransport(session);
    setStatus(session, "Ошибка", message);
}

function noMoreCandidates(session) {
    clearTransport(session);
    setMediaState(session);
    terminalError(session, "Браузер не поддерживает кодеки этого канала");
}

function nextCandidate(session) {
    clearTransport(session);
    session.retryCount = 0;
    session.candidateIndex++;
    if (session.candidateIndex >= session.candidates.length) {
        noMoreCandidates(session);
        return;
    }
    connectCurrent(session);
}

function connectionFailed(session, message) {
    if (session.disposed || session.status === "Ошибка подключения") return;
    clearTransport(session);
    if (session.retryCount < MAX_RETRIES) {
        session.retryCount++;
        setStatus(session, "Подключение", `Попытка переподключения ${session.retryCount} из ${MAX_RETRIES}`);
        session.retryTimer = setTimeout(() => connectCurrent(session), 400 * session.retryCount);
        return;
    }
    setStatus(session, "Ошибка подключения", message || "Не удалось подключиться к потоку");
}

function playbackFailed(session, message) {
    if (session.disposed) return;
    clearTransport(session);
    session.candidateIndex++;
    if (session.candidateIndex < session.candidates.length) {
        session.retryCount = 0;
        connectCurrent(session);
        return;
    }
    terminalError(session, message || "Не удалось воспроизвести поток");
}

function connectCurrent(session) {
    if (session.disposed) return;
    const candidate = session.candidates[session.candidateIndex];
    if (!candidate) {
        noMoreCandidates(session);
        return;
    }

    setMediaState(session, candidate);
    setStatus(session, "Подключение");
    const generation = ++session.generation;
    let socket;
    try {
        const url = new URL(candidate.path, session.serverAddress);
        url.protocol = url.protocol === "https:" ? "wss:" : "ws:";
        socket = new WebSocket(url);
    } catch {
        connectionFailed(session, "Не удалось открыть соединение с сервером");
        return;
    }
    session.socket = socket;
    socket.binaryType = "arraybuffer";
    session.connectionTimer = setTimeout(() => {
        if (session.generation === generation) connectionFailed(session, "Сервер не отвечает на запрос потока");
    }, session.retryCount === 0 ? 15000 : 8000);

    socket.onmessage = event => {
        if (session.disposed || session.generation !== generation || session.socket !== socket) return;
        if (typeof event.data !== "string") {
            const data = event.data;
            clearTimeout(session.inactivityTimer);
            session.inactivityTimer = setTimeout(() => {
                if (session.generation === generation) connectionFailed(session, "Поток перестал поступать");
            }, 12000);
            session.queue.push(data);
            session.queueBytes += data.byteLength;
            if (session.queueBytes > MAX_QUEUE_BYTES) {
                playbackFailed(session, "Поток поступает быстрее, чем браузер его обрабатывает");
                return;
            }
            flush(session, generation);
            return;
        }

        let message;
        try { message = JSON.parse(event.data); }
        catch { playbackFailed(session, "Некорректный ответ сервера"); return; }

        if (message.type === "unsupported") {
            nextCandidate(session);
            return;
        }
        if (message.type !== "ready") return;
        if (!message.mime || typeof MediaSource === "undefined" || !MediaSource.isTypeSupported(message.mime)) {
            nextCandidate(session);
            return;
        }

        clearTimeout(session.connectionTimer);
        session.connectionTimer = null;
        const mediaSource = new MediaSource();
        session.mediaSource = mediaSource;
        session.objectUrl = URL.createObjectURL(mediaSource);
        session.video.src = session.objectUrl;
        session.bufferTimer = setTimeout(() => {
            if (!session.started && session.generation === generation) playbackFailed(session, "Поток не начал воспроизведение");
        }, 20000);
        mediaSource.addEventListener("sourceopen", () => {
            if (session.disposed || session.generation !== generation || session.mediaSource !== mediaSource) return;
            try {
                const buffer = mediaSource.addSourceBuffer(message.mime);
                session.sourceBuffer = buffer;
                buffer.addEventListener("updateend", () => {
                    if (session.generation !== generation) return;
                    syncLivePosition(session);
                    flush(session, generation);
                    tryStart(session, generation);
                });
                buffer.addEventListener("error", () => {
                    if (session.generation === generation) playbackFailed(session, "Ошибка декодирования потока");
                });
                flush(session, generation);
            } catch {
                playbackFailed(session, "Браузер не смог открыть поток");
            }
        }, { once: true });
    };

    socket.onerror = () => {
        if (session.generation === generation && session.socket === socket)
            connectionFailed(session, "Ошибка подключения к потоку");
    };
    socket.onclose = () => {
        if (session.generation === generation && session.socket === socket)
            connectionFailed(session, "Соединение с потоком закрыто");
    };
}

function flush(session, generation) {
    const buffer = session.sourceBuffer;
    if (session.disposed || session.generation !== generation || !buffer || buffer.updating || session.mediaSource?.readyState !== "open") return;
    try {
        if (buffer.buffered.length) {
            const start = buffer.buffered.start(0);
            if (session.video.currentTime - start > 15) {
                buffer.remove(start, Math.max(start, session.video.currentTime - 5));
                return;
            }
        }
        const chunk = session.queue[0];
        if (!chunk) return;
        buffer.appendBuffer(chunk);
        session.queue.shift();
        session.queueBytes = Math.max(0, session.queueBytes - chunk.byteLength);
    } catch (error) {
        if (error?.name === "QuotaExceededError" && buffer.buffered.length) {
            const start = buffer.buffered.start(0);
            const end = buffer.buffered.end(buffer.buffered.length - 1);
            const removeEnd = Math.min(end, Math.max(start + 1, session.video.currentTime - 2));
            if (removeEnd > start) {
                try { buffer.remove(start, removeEnd); return; } catch { }
            }
        }
        playbackFailed(session, "Не удалось обработать фрагмент потока");
    }
}

function tryStart(session, generation) {
    if (session.started || session.disposed || session.generation !== generation || !session.sourceBuffer?.buffered.length) return;
    const buffer = session.sourceBuffer.buffered;
    const start = buffer.start(0);
    const end = buffer.end(buffer.length - 1);
    if (end - start < 0.2) return;
    session.video.currentTime = Math.max(start, end - TARGET_LEAD);
    session.video.volume = session.volume;
    session.video.muted = false;
    session.video.play().then(() => {
        session.started = true;
        session.retryCount = 0;
        clearTimeout(session.bufferTimer);
    }).catch(() => {
        if (session.generation !== generation) return;
        session.video.muted = true;
        session.video.play().then(() => {
            session.started = true;
            clearTimeout(session.bufferTimer);
            publish(session);
        }).catch(() => {
            if (session.audioState === "available") {
                publish(session);
            } else {
                playbackFailed(session, "Браузер заблокировал автоматическое воспроизведение");
            }
        });
    });
}

function syncLivePosition(session) {
    const buffer = session.sourceBuffer;
    const video = session.video;
    if (!buffer || buffer.updating || !buffer.buffered.length) return;
    const start = buffer.buffered.start(0);
    const end = buffer.buffered.end(buffer.buffered.length - 1);
    if (!session.started) return;
    if (video.currentTime < start || video.currentTime > end || end - video.currentTime > MAX_LEAD)
        video.currentTime = Math.max(start, end - TARGET_LEAD);
}

function onPlaying(session) {
    if (session.disposed) return;
    session.started = true;
    session.retryCount = 0;
    clearTimeout(session.bufferTimer);
    setStatus(session, "В эфире");
}

function dispose(session) {
    if (!session || session.disposed) return;
    session.disposed = true;
    clearTimeout(session.hideTimer);
    clearTransport(session);
    session.video.removeEventListener("playing", session.onPlaying);
    session.video.removeEventListener("timeupdate", session.onTimeUpdate);
    session.container.removeEventListener("pointermove", session.onPointerMove);
    session.container.removeEventListener("pointerleave", session.onPointerLeave);
    session.container.removeEventListener("focusin", session.onFocusIn);
    session.container.removeEventListener("focusout", session.onFocusOut);
    document.removeEventListener("keydown", session.onKeyDown);
    document.removeEventListener("fullscreenchange", session.onFullscreenChange);
    if (document.fullscreenElement === session.container)
        void document.exitFullscreen().catch(() => {});
    setPseudoFullscreen(session.container, false);
    session.container.classList.remove("controls-visible");
    sessions.delete(session.video);
}

export async function start(container, video, serverAddress, options, hasAudio, hasVideo, callback) {
    dispose(sessions.get(video));
    const session = {
        container, video, serverAddress, callback,
        candidates: makeCandidates(options), candidateIndex: 0, retryCount: 0,
        channelHasAudio: hasAudio, channelHasVideo: hasVideo,
        audioState: "loading", videoState: "loading", status: "Подключение", error: null,
        volume: 0.75, socket: null, mediaSource: null,
        sourceBuffer: null, objectUrl: null, queue: [], queueBytes: 0,
        generation: 0, started: false, disposed: false, inactivityTimer: null
    };
    sessions.set(video, session);
    video.volume = session.volume;
    video.muted = false;
    session.onPlaying = () => onPlaying(session);
    session.onTimeUpdate = () => syncLivePosition(session);
    session.onPointerMove = () => {
        container.classList.add("controls-visible");
        scheduleHide(session);
    };
    session.onPointerLeave = () => scheduleHide(session);
    session.onFocusIn = () => {
        clearTimeout(session.hideTimer);
        container.classList.add("controls-visible");
    };
    session.onFocusOut = () => scheduleHide(session);
    session.onKeyDown = event => {
        if (event.code !== "KeyF" || event.repeat || event.altKey || event.ctrlKey || event.metaKey) return;
        const target = event.target;
        if (target instanceof HTMLElement && target.closest("input, textarea, select, [contenteditable='true']")) return;
        if (!container.matches(":hover") && !container.contains(document.activeElement)) return;
        event.preventDefault();
        void toggleFullscreen(container, session.video);
    };
    session.onFullscreenChange = () => publish(session);
    video.addEventListener("playing", session.onPlaying);
    video.addEventListener("timeupdate", session.onTimeUpdate);
    container.addEventListener("pointermove", session.onPointerMove);
    container.addEventListener("pointerleave", session.onPointerLeave);
    container.addEventListener("focusin", session.onFocusIn);
    container.addEventListener("focusout", session.onFocusOut);
    document.addEventListener("keydown", session.onKeyDown);
    document.addEventListener("fullscreenchange", session.onFullscreenChange);
    container.classList.add("controls-visible");

    if (!session.candidates.length) {
        setMediaState(session);
        terminalError(session, typeof MediaSource === "undefined" ? "Браузер не поддерживает Media Source Extensions" : "Нет поддерживаемых браузером форматов потока");
        return;
    }
    connectCurrent(session);
}

export function stop(container, video) {
    const session = sessions.get(video);
    if (session && session.container === container) dispose(session);
}

export function reconnect(container, video) {
    const session = sessions.get(video);
    if (!session || session.container !== container) return;
    clearTransport(session);
    session.candidateIndex = 0;
    session.retryCount = 0;
    connectCurrent(session);
}

export function toggleMute(video) {
    const session = sessions.get(video);
    if (!session || session.audioState !== "available") return;
    video.muted = !video.muted;
    if (!video.muted) {
        video.volume = session.volume;
        video.play().then(() => publish(session)).catch(() => {
            video.muted = true;
            publish(session);
        });
    } else {
        publish(session);
    }
}

export function setVolume(video, volume) {
    const session = sessions.get(video);
    if (!session || session.audioState !== "available") return;
    session.volume = Math.max(0, Math.min(1, Number(volume) || 0));
    video.volume = session.volume;
    if (session.volume > 0) video.muted = false;
    publish(session);
}

export async function toggleFullscreen(container, video) {
    const session = video ? sessions.get(video) : null;

    if (container.classList.contains("player-pseudo-fullscreen")) {
        setPseudoFullscreen(container, false);
        if (session) publish(session);
        return;
    }

    if (document.fullscreenElement === container) {
        try { await document.exitFullscreen(); } catch { }
        if (session) publish(session);
        return;
    }

    if (typeof container.requestFullscreen === "function") {
        try {
            await container.requestFullscreen();
            if (document.fullscreenElement === container) {
                if (session) publish(session);
                return;
            }
        } catch { }
    }

    setPseudoFullscreen(container, true);
    if (session) publish(session);
}
