// MSE/WebSocket player for the browser client.
//
// The video runs in an HTML <video> element that is positioned over the Avalonia canvas: Avalonia
// renders into #out, the player floats above it. Streams arrive from the server's /mse/{container}
// WebSocket: the first text frame is a JSON control message ("ready" with the exact MIME, or
// "unsupported"), everything after is binary init/segments fed into a MediaSource SourceBuffer.
//
// Because the <video> composites above the Avalonia canvas, the control bar must live in the same
// layer as the video: it is an HTML overlay inside .nt-player (see app.css), driven entirely here.
// Play/pause/mute/volume/reconnect/fullscreen act on the element locally for instant feedback;
// resulting state is reported to C# through the session callback.
//
// Registered as the "player" JS module; C# talks to it through [JSImport] (see BrowserPlayerSession).

const LIVE_EDGE_TOLERANCE = 3;
const BUFFER_KEEP = 10;
// Очередь фрагментов до SourceBuffer. Без предела медленный append (или вкладка в фоне)
// копит память: сеть продолжает получать фрагменты, а буфер не успевает их принимать.
const MAX_QUEUED_FRAGMENTS = 32;

export function registerPlayer(dotnetRuntime) {
    const sessions = new Map();
    let nextHandle = 1;
    let globalListenersAdded = false;

    const ICON = {
        play: '<svg viewBox="0 0 24 24"><path fill="currentColor" d="M8 5v14l11-7z"/></svg>',
        pause: '<svg viewBox="0 0 24 24"><path fill="currentColor" d="M6 5h4v14H6zm8 0h4v14h-4z"/></svg>',
        volume: '<svg viewBox="0 0 24 24"><path fill="currentColor" d="M3 9v6h4l5 5V4L7 9H3zm13.5 3a4.5 4.5 0 0 0-2.5-4v8a4.5 4.5 0 0 0 2.5-4z"/></svg>',
        mute: '<svg viewBox="0 0 24 24"><path fill="currentColor" d="M3 9v6h4l5 5V4L7 9H3z"/><path fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" d="M16 9l6 6M22 9l-6 6"/></svg>',
        reconnect: '<svg viewBox="0 0 24 24"><path fill="currentColor" d="M12 5V2L7 6l5 4V7a5 5 0 1 1-5 5H5a7 7 0 1 0 7-7z"/></svg>',
        fullscreen: '<svg viewBox="0 0 24 24"><path fill="currentColor" d="M4 4h6v2H6v4H4V4zm10 0h6v6h-2V6h-4V4zM4 14h2v4h4v2H4v-6zm14 0h2v6h-6v-2h4v-4z"/></svg>',
        exitFullscreen: '<svg viewBox="0 0 24 24"><path fill="currentColor" d="M9 3h2v6H5V7h4V3zm4 0h2v4h4v2h-6V3zM5 15h6v6H9v-4H5v-2zm10 0h4v2h-4v4h-2v-6h2z"/></svg>',
        audio: '<svg viewBox="0 0 24 24"><path fill="currentColor" d="M12 3v10.55A4 4 0 1 0 14 17V7h4V3h-6z"/></svg>',
    };

    function notify(session, state) {
        if (!session.callback) return;
        try {
            session.callback(session.handle, state);
        } catch (error) {
            console.error("player callback failed", error);
        }
    }

    // Creates a session and returns its handle. The callback receives (handle, state) and is the only
    // way the player reports back: "connecting" | "playing" | "paused" | "ended" | "error:..." |
    // "fullscreen:true|false" | "muted:true|false" | "volume:0.42".
    function create(callback) {
        const handle = nextHandle++;
        sessions.set(handle, {
            handle,
            callback,
            container: null,
            video: null,
            bar: null,
            audioOnlyEl: null,
            audioOnlyCaptionEl: null,
            playBtn: null,
            muteBtn: null,
            volumeEl: null,
            statusEl: null,
            mediaStatusEl: null,
            fsBtn: null,
            hideTimer: null,
            ws: null,
            ms: null,
            sb: null,
            queue: [],
            url: null,
            generation: 0,
            closing: true,
            hasError: false,
            volume: 1,
            muted: false,
        });
        return handle;
    }

    function ensureGlobalListeners() {
        if (globalListenersAdded) return;
        globalListenersAdded = true;

        const overPlayer = (event, callback) => {
            for (const session of sessions.values()) {
                const container = session.container;
                if (!container) continue;
                const rect = container.getBoundingClientRect();
                if (rect.width <= 0 || rect.height <= 0) continue;
                if (event.clientX >= rect.left && event.clientX <= rect.right &&
                    event.clientY >= rect.top && event.clientY <= rect.bottom) {
                    callback(session);
                }
            }
        };

        document.addEventListener("pointermove", (event) => overPlayer(event, showBar));
        document.addEventListener("pointerdown", (event) => overPlayer(event, showBar));
        document.addEventListener("touchstart", (event) => {
            const touch = event.touches[0];
            if (touch) overPlayer({ clientX: touch.clientX, clientY: touch.clientY }, showBar);
        }, { passive: true });

        // Один слушатель на страницу: раньше он добавлялся на каждую сессию и никогда
        // не снимался, из-за чего закрытые сессии оставались в памяти.
        document.addEventListener("fullscreenchange", () => {
            for (const session of sessions.values()) {
                if (document.fullscreenElement === session.container) {
                    session.bar?.classList.add("visible");
                    scheduleHide(session);
                }
                updateFullscreenIcon(session);
                notify(session, "fullscreen:" + (document.fullscreenElement !== null));
            }
        });
    }

    function ensureElements(session) {
        if (session.container) return;
        ensureGlobalListeners();

        const container = document.createElement("div");
        container.className = "nt-player";

        const video = document.createElement("video");
        video.className = "nt-player-video";
        video.playsInline = true;
        video.muted = session.muted;
        video.volume = session.volume;

        const audioOnly = document.createElement("div");
        audioOnly.className = "nt-audio-only";
        audioOnly.innerHTML =
            '<div class="nt-audio-only-icon">' + ICON.audio + '</div>' +
            '<div class="nt-audio-only-text">Только звук</div>' +
            '<div class="nt-audio-only-caption"></div>';

        const bar = document.createElement("div");
        bar.className = "nt-player-bar";
        bar.innerHTML =
            '<button type="button" class="nt-btn nt-play" title="Пауза / воспроизведение"></button>' +
            '<button type="button" class="nt-btn nt-mute" title="Звук"></button>' +
            '<input type="range" class="nt-volume" min="0" max="1" step="0.01" value="' + session.volume + '" title="Громкость">' +
            '<span class="nt-media-status"></span>' +
            '<span class="nt-status"></span>' +
            '<button type="button" class="nt-btn nt-reconnect" title="Переподключить"></button>' +
            '<button type="button" class="nt-btn nt-fullscreen" title="Во весь экран"></button>';

        container.appendChild(video);
        container.appendChild(audioOnly);
        container.appendChild(bar);
        document.body.appendChild(container);

        session.container = container;
        session.video = video;
        session.bar = bar;
        session.audioOnlyEl = audioOnly;
        session.audioOnlyCaptionEl = audioOnly.querySelector(".nt-audio-only-caption");
        session.playBtn = bar.querySelector(".nt-play");
        session.muteBtn = bar.querySelector(".nt-mute");
        session.volumeEl = bar.querySelector(".nt-volume");
        session.statusEl = bar.querySelector(".nt-status");
        session.mediaStatusEl = bar.querySelector(".nt-media-status");
        session.fsBtn = bar.querySelector(".nt-fullscreen");

        session.playBtn.innerHTML = ICON.play;
        session.muteBtn.innerHTML = ICON.volume;
        session.fsBtn.innerHTML = ICON.fullscreen;

        const stop = (event) => event.stopPropagation();
        bar.addEventListener("pointerdown", stop);
        bar.addEventListener("click", stop);

        session.playBtn.addEventListener("click", () => {
            if (!session.video) return;
            if (session.video.paused) session.video.play().catch(() => { /* may need a gesture */ });
            else session.video.pause();
            showBar(session);
        });

        session.muteBtn.addEventListener("click", () => {
            if (!session.video) return;
            session.video.muted = !session.video.muted;
            showBar(session);
        });

        session.volumeEl.addEventListener("input", () => {
            if (!session.video) return;
            const value = parseFloat(session.volumeEl.value);
            session.video.volume = value;
            if (value > 0 && session.video.muted) session.video.muted = false;
            showBar(session);
        });

        bar.querySelector(".nt-reconnect").addEventListener("click", () => {
            reconnect(session.handle, session.url);
            showBar(session);
        });

        session.fsBtn.addEventListener("click", () => toggleFullscreen(session.handle));

        video.addEventListener("playing", () => {
            updatePlayIcon(session);
            setStatus(session, "В эфире", false);
            notify(session, "playing");
            scheduleHide(session);
        });
        video.addEventListener("pause", () => {
            updatePlayIcon(session);
            setStatus(session, "Пауза", false);
            notify(session, "paused");
            showBar(session);
        });
        video.addEventListener("waiting", () => {
            setStatus(session, "Подключение…", false);
            showBar(session);
            notify(session, "connecting");
        });
        video.addEventListener("ended", () => {
            setStatus(session, "Завершено", false);
            notify(session, "ended");
            showBar(session);
        });
        video.addEventListener("error", () => {
            if (session.closing) return;
            setStatus(session, "Ошибка воспроизведения", true);
            notify(session, "decoderError:ошибка воспроизведения");
            showBar(session);
        });
        video.addEventListener("volumechange", () => {
            updateMuteIcon(session);
            if (session.volumeEl) session.volumeEl.value = String(session.video.volume);
            notify(session, "muted:" + session.video.muted);
            notify(session, "volume:" + session.video.volume);
        });

    }

    function updatePlayIcon(session) {
        if (!session.playBtn || !session.video) return;
        session.playBtn.innerHTML = session.video.paused ? ICON.play : ICON.pause;
    }

    function updateMuteIcon(session) {
        if (!session.muteBtn || !session.video) return;
        session.muteBtn.innerHTML = session.video.muted || session.video.volume === 0 ? ICON.mute : ICON.volume;
    }

    function updateFullscreenIcon(session) {
        if (!session.fsBtn) return;
        session.fsBtn.innerHTML =
            document.fullscreenElement === session.container ? ICON.exitFullscreen : ICON.fullscreen;
    }

    function setStatus(session, text, isError) {
        if (!session.statusEl) return;
        session.statusEl.textContent = text;
        session.statusEl.classList.toggle("error", !!isError);
    }

    function showBar(session) {
        if (!session.bar) return;
        session.bar.classList.add("visible");
        scheduleHide(session);
    }

    function scheduleHide(session) {
        if (session.hideTimer) {
            clearTimeout(session.hideTimer);
            session.hideTimer = null;
        }
        if (!session.video || session.video.paused || session.video.ended) return;
        if (session.hasError || session.mediaStatusEl?.textContent) return;
        if (session.statusEl?.textContent === "Подключение…") return;
        session.hideTimer = setTimeout(() => {
            session.hideTimer = null;
            if (session.video && !session.video.paused && !session.video.ended)
                session.bar?.classList.remove("visible");
        }, 3000);
    }

    function open(handle, url) {
        const session = sessions.get(handle);
        if (!session) return;
        teardown(session);
        session.url = url;
        session.closing = false;
        connect(session);
    }

    function connect(session) {
        ensureElements(session);
        session.hasError = false;
        setStatus(session, "Подключение…", false);
        showBar(session);
        notify(session, "connecting");

        let socket;
        try {
            socket = new WebSocket(session.url);
        } catch (error) {
            setStatus(session, "Ошибка: " + error.message, true);
            notify(session, "error:" + error.message);
            return;
        }

        socket.binaryType = "arraybuffer";
        session.ws = socket;
        const generation = ++session.generation;

        socket.onmessage = (event) => {
            if (generation !== session.generation || session.closing) return;
            if (typeof event.data === "string")
                handleControl(session, event.data);
            else {
                session.queue.push(new Uint8Array(event.data));
                if (session.queue.length > MAX_QUEUED_FRAGMENTS)
                    session.queue.shift(); // дропаем самый старый фрагмент, память важнее
                flush(session);
            }
        };
        socket.onerror = () => {
            if (generation !== session.generation || session.closing) return;
            setStatus(session, "Ошибка соединения с сервером", true);
            notify(session, "error:ошибка соединения с сервером");
        };
        socket.onclose = () => {
            if (generation !== session.generation || session.ws !== socket) return;
            session.ws = null;
            if (!session.closing) {
                setStatus(session, "Соединение закрыто", true);
                notify(session, "closed");
            }
        };
    }

    function handleControl(session, text) {
        let message;
        try {
            message = JSON.parse(text);
        } catch {
            return;
        }

        if (message.type === "unsupported") {
            const reason = message.reason || "канал не поддерживается";
            setStatus(session, "Не поддерживается", false);
            notify(session, "serverUnsupported:" + reason);
            session.closing = true;
            closeSocket(session);
            return;
        }
        if (message.type !== "ready") return;

        const mime = message.mime || "";
        notify(session, "ready:" + JSON.stringify({ mime: mime, selection: message.selection || "" }));

        if (typeof MediaSource === "undefined" || !MediaSource.isTypeSupported(mime)) {
            notify(session, "clientUnsupported:" + mime);
            session.closing = true;
            closeSocket(session);
            return;
        }

        const mediaSource = new MediaSource();
        session.ms = mediaSource;
        session.video.src = URL.createObjectURL(mediaSource);

        mediaSource.addEventListener("sourceopen", () => {
            try {
                const sourceBuffer = mediaSource.addSourceBuffer(mime);
                session.sb = sourceBuffer;
                sourceBuffer.addEventListener("updateend", () => flush(session));
                flush(session);
                session.video.play().catch(() => { /* autoplay may be blocked until a gesture */ });
            } catch (error) {
                setStatus(session, "Ошибка: " + error.message, true);
                notify(session, "decoderError:" + error.message);
                session.closing = true;
                closeSocket(session);
            }
        });
    }

    function flush(session) {
        const sourceBuffer = session.sb;
        if (!sourceBuffer || sourceBuffer.updating) return;
        if (!session.ms || session.ms.readyState !== "open") return;

        if (session.queue.length === 0) {
            keepAtLiveEdge(session);
            return;
        }

        const next = session.queue.shift();
        try {
            sourceBuffer.appendBuffer(next);
        } catch (error) {
            if (error && error.name === "QuotaExceededError") {
                // Буфер MSE переполнен: сбрасываем очередь и освобождаем хвост.
                // updateend после remove снова вызовет flush.
                session.queue.length = 0;
                try {
                    const buffered = sourceBuffer.buffered;
                    if (session.video && buffered.length > 0) {
                        const start = buffered.start(0);
                        const position = session.video.currentTime;
                        sourceBuffer.remove(start, Math.max(start, position - BUFFER_KEEP));
                    }
                } catch {
                    // remove может конфликтовать с текущим append - не критично
                }
                setStatus(session, "Буфер переполнен", true);
                return;
            }
            notify(session, "error:" + error.message);
        }
    }

    // Keeps the live position near the right edge and drops the old buffer tail.
    function keepAtLiveEdge(session) {
        const sourceBuffer = session.sb;
        const video = session.video;
        if (!sourceBuffer || sourceBuffer.updating || !video || sourceBuffer.buffered.length === 0) return;

        const start = sourceBuffer.buffered.start(0);
        const end = sourceBuffer.buffered.end(sourceBuffer.buffered.length - 1);
        let position = video.currentTime;

        if (position < start || position > end) {
            position = start;
            video.currentTime = position;
        } else if (end - position > LIVE_EDGE_TOLERANCE) {
            position = end;
            video.currentTime = position;
        }

        if (!sourceBuffer.updating && position - start > BUFFER_KEEP) {
            try {
                sourceBuffer.remove(start, position - LIVE_EDGE_TOLERANCE);
            } catch {
                // Remove can race with appends on some browsers; harmless.
            }
        }

        if (video.paused && video.readyState >= 2) {
            video.play().catch(() => { /* autoplay may need a gesture */ });
        }
    }

    function play(handle) {
        const session = sessions.get(handle);
        session?.video?.play().catch(() => { /* ignore autoplay rejection */ });
    }

    function pause(handle) {
        sessions.get(handle)?.video?.pause();
    }

    function setVolume(handle, volume) {
        const session = sessions.get(handle);
        if (!session) return;
        session.volume = volume;
        if (session.video) session.video.volume = volume;
    }

    function setMuted(handle, muted) {
        const session = sessions.get(handle);
        if (!session) return;
        session.muted = muted;
        if (session.video) session.video.muted = muted;
    }

    function toggleFullscreen(handle) {
        const session = sessions.get(handle);
        if (!session?.container) return;
        // Fullscreen the player container itself, so the video and the HTML bar fill the screen.
        if (document.fullscreenElement)
            void document.exitFullscreen().catch(() => { /* not allowed */ });
        else
            session.container.requestFullscreen?.().catch(() => { /* not allowed */ });
    }

    function reconnect(handle, url) {
        const session = sessions.get(handle);
        if (!session) return;
        teardown(session);
        session.url = url;
        session.closing = false;
        setStatus(session, "Подключение…", false);
        connect(session);
    }

    function close(handle) {
        const session = sessions.get(handle);
        if (!session) return;
        if (session.hideTimer) clearTimeout(session.hideTimer);
        session.closing = true;
        teardown(session);
        session.container?.remove();
        sessions.delete(handle);
    }

    function teardown(session) {
        closeSocket(session);

        if (session.ms) {
            try {
                session.ms.endOfStream?.();
            } catch {
                // SourceBuffer may already be detached.
            }
        }
        if (session.video) {
            session.video.pause();
            if (session.video.src) URL.revokeObjectURL(session.video.src);
            session.video.removeAttribute("src");
            session.video.load?.();
        }

        session.ms = null;
        session.sb = null;
        session.queue = [];
    }

    function closeSocket(session) {
        const socket = session.ws;
        if (!socket) return;
        session.ws = null;
        try {
            socket.close();
        } catch {
            // Already closed.
        }
    }

    // Hides the HTML layer while an Avalonia overlay (menu, dialog, notification) covers the content.
    function setVisible(handle, visible) {
        const session = sessions.get(handle);
        if (!session?.container) return;
        session.container.style.visibility = visible ? "visible" : "hidden";
        if (!visible) session.bar?.classList.remove("visible");
    }

    function setMediaStatus(handle, text) {
        const session = sessions.get(handle);
        if (!session?.mediaStatusEl) return;
        session.mediaStatusEl.textContent = text || "";
        session.mediaStatusEl.style.display = text ? "inline-flex" : "none";
        if (text) showBar(session);
    }

    function setAudioState(handle, available, unsupported) {
        const session = sessions.get(handle);
        if (!session) return;

        const title = available
            ? "Звук"
            : unsupported
                ? "Звук не поддерживается"
                : "В канале нет звука";

        if (session.muteBtn) {
            session.muteBtn.disabled = !available;
            session.muteBtn.title = title;
        }

        if (session.volumeEl) {
            session.volumeEl.disabled = !available;
            session.volumeEl.title = title;
        }
    }

    function setVideoState(handle, audioOnly, caption) {
        const session = sessions.get(handle);
        if (!session?.audioOnlyEl) return;

        session.audioOnlyEl.classList.toggle("visible", audioOnly);
        if (session.audioOnlyCaptionEl) {
            session.audioOnlyCaptionEl.textContent = audioOnly ? caption : "";
        }
    }

    function setError(handle, message) {
        const session = sessions.get(handle);
        if (!session) return;
        session.hasError = true;
        setStatus(session, message, true);
        showBar(session);
    }

    // Places the video over the control: rect is in Avalonia DIP, which maps 1:1 to CSS pixels.
    // Ignored while the container is the fullscreen element (the browser owns its size then).
    function setBounds(handle, x, y, width, height) {
        const session = sessions.get(handle);
        if (!session?.container) return;
        if (document.fullscreenElement === session.container) return;

        const host = document.getElementById("out");
        const rect = host ? host.getBoundingClientRect() : { left: 0, top: 0 };
        const style = session.container.style;
        style.left = (rect.left + x) + "px";
        style.top = (rect.top + y) + "px";
        style.width = width + "px";
        style.height = height + "px";
    }

    function isTypeSupported(mime) {
        if (!mime) return true;
        if (typeof MediaSource === "undefined") return false;
        try {
            return MediaSource.isTypeSupported(mime);
        } catch {
            return false;
        }
    }

    dotnetRuntime.setModuleImports("player", {
        create,
        open,
        play,
        pause,
        setVolume,
        setMuted,
        toggleFullscreen,
        reconnect,
        close,
        setBounds,
        setVisible,
        setMediaStatus,
        setAudioState,
        setVideoState,
        setError,
        isTypeSupported,
    });
}
