// Minimal MSE player: consumes the fMP4 stream served by the backend's /mse/{path} WebSocket.
// First message is the cached init segment (ftyp+moov), every later message is a moof+mdat fragment.

const players = new Map();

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

// The profile/level bytes depend on what the source is actually encoding at, so they are read from
// the init segment rather than hardcoded — a mismatch makes addSourceBuffer throw.
function detectCodecs(initSegment) {
    const view = new DataView(initSegment.buffer, initSegment.byteOffset, initSegment.byteLength);
    const moov = readBoxes(view, 0, initSegment.byteLength).find(b => b.type === 'moov');
    if (!moov) return null;

    const codecs = [];
    const traks = readBoxes(view, moov.bodyStart, moov.end).filter(b => b.type === 'trak');
    for (const trak of traks) {
        const stsd = findBoxPath(view, trak, ['mdia', 'minf', 'stbl', 'stsd']);
        if (!stsd) continue;
        // stsd body: version+flags (4) + entry_count (4), then sample entries as normal boxes.
        for (const entry of readBoxes(view, stsd.bodyStart + 8, stsd.end)) {
            if (entry.type === 'avc1' || entry.type === 'avc3') {
                const avcC = readBoxes(view, entry.bodyStart + 78, entry.end).find(b => b.type === 'avcC');
                if (avcC) {
                    const hex = n => n.toString(16).padStart(2, '0');
                    codecs.push(`avc1.${hex(view.getUint8(avcC.bodyStart + 1))}` +
                        `${hex(view.getUint8(avcC.bodyStart + 2))}${hex(view.getUint8(avcC.bodyStart + 3))}`);
                }
            } else if (entry.type === 'hev1' || entry.type === 'hvc1') {
                codecs.push('hev1.1.6.L93.B0');
            } else if (entry.type === 'mp4a') {
                codecs.push('mp4a.40.2');
            }
        }
    }
    return codecs.length ? codecs.join(', ') : null;
}

class MsePlayer {
    constructor(video, url, dotNetRef) {
        this.video = video;
        this.url = url;
        this.dotNetRef = dotNetRef;
        this.pending = [];
        this.sourceBuffer = null;
        this.stopped = false;

        this.mediaSource = new MediaSource();
        this.objectUrl = URL.createObjectURL(this.mediaSource);
        video.src = this.objectUrl;

        this.mediaSource.addEventListener('sourceopen', () => this.openSocket(), { once: true });
    }

    report(state, message) {
        if (this.dotNetRef) {
            this.dotNetRef.invokeMethodAsync('OnPlayerState', state, message ?? '').catch(() => { });
        }
    }

    openSocket() {
        if (this.stopped) return;
        this.ws = new WebSocket(this.url);
        this.ws.binaryType = 'arraybuffer';
        this.ws.onopen = () => this.report('connected', '');
        this.ws.onerror = () => this.report('error', 'Ошибка WebSocket-соединения');
        this.ws.onclose = e => { if (!this.stopped) this.report('closed', `Соединение закрыто (${e.code})`); };
        this.ws.onmessage = e => this.onChunk(new Uint8Array(e.data));
    }

    onChunk(chunk) {
        if (this.stopped) return;
        if (!this.sourceBuffer) {
            const codecs = detectCodecs(chunk);
            if (!codecs) { this.report('error', 'Не удалось определить кодеки из init-сегмента'); return; }
            const mime = `video/mp4; codecs="${codecs}"`;
            if (!MediaSource.isTypeSupported(mime)) {
                this.report('error', `Браузер не поддерживает ${mime}`);
                return;
            }
            try {
                this.sourceBuffer = this.mediaSource.addSourceBuffer(mime);
            } catch (err) {
                this.report('error', `addSourceBuffer: ${err}`);
                return;
            }
            this.sourceBuffer.mode = 'segments';
            this.sourceBuffer.addEventListener('updateend', () => this.flush());
            this.report('playing', '');
        }
        this.pending.push(chunk);
        this.flush();
    }

    flush() {
        if (this.stopped || !this.sourceBuffer || this.sourceBuffer.updating || this.pending.length === 0) return;
        try {
            this.sourceBuffer.appendBuffer(this.pending.shift());
        } catch (err) {
            this.report('error', `appendBuffer: ${err}`);
        }
    }

    stop() {
        this.stopped = true;
        this.pending = [];
        if (this.ws) { try { this.ws.close(); } catch { } this.ws = null; }
        if (this.mediaSource && this.mediaSource.readyState === 'open') {
            try { this.mediaSource.endOfStream(); } catch { }
        }
        URL.revokeObjectURL(this.objectUrl);
        this.video.removeAttribute('src');
        this.video.load();
    }
}

export function start(id, video, url, dotNetRef) {
    stop(id);
    players.set(id, new MsePlayer(video, url, dotNetRef));
}

export function stop(id) {
    const player = players.get(id);
    if (player) {
        player.stop();
        players.delete(id);
    }
}
