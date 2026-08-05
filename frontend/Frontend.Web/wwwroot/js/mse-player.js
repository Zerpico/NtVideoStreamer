// MSE Player for NtStreamer - based on working wsPlayer implementation
// Uses MP4Box.js for parsing init segment and detecting codecs

import { MP4Box } from './mp4box.all.js';

let msePlayers = new Map();

export function start(videoElementId, channelPath, wsUrl, dotNetRef) {
    if (msePlayers.has(videoElementId)) {
        stop(videoElementId);
    }

    const videoElement = document.getElementById(videoElementId);
    if (!videoElement) {
        console.error(`[MSE] Video element ${videoElementId} not found`);
        return;
    }

    const config = {
        videoElementId,
        channelPath,
        wsUrl,
        dotNetRef,
        videoElement,
        ws: null,
        mediaSource: null,
        sourceBuffer: null,
        frameQueue: [],
        firstMessage: true,
        isStopping: false,
        shouldReconnect: true,
        reconnectAttempts: 0,
        maxReconnectAttempts: 5,
        reconnectTimeouts: [0, 500, 1000, 2000, 3000],
        reconnectTimer: null,
        isReconnecting: false
    };

    msePlayers.set(videoElementId, config);
    connect(config);
}

function connect(config) {
    if (config.isStopping) return;

    const { videoElementId, wsUrl, dotNetRef } = config;

    console.log(`[MSE ${videoElementId}] Connecting to ${wsUrl}`);

    if (dotNetRef) {
        dotNetRef.invokeMethodAsync('OnConnectionStateChanged', 'connecting');
    }

    try {
        config.ws = new WebSocket(wsUrl);
        config.ws.binaryType = 'arraybuffer';
        config.ws.onopen = () => handleOpen(config);
        config.ws.onclose = (event) => handleClose(config, event);
        config.ws.onerror = (error) => handleError(config, error);
        config.ws.onmessage = (event) => handleMessage(config, event);
        config.firstMessage = true;
    } catch (error) {
        console.error(`[MSE ${videoElementId}] Error creating WebSocket:`, error);
        handleError(config, error);
    }
}

function handleOpen(config) {
    console.log(`[MSE ${config.videoElementId}] WebSocket connected`);
    config.isReconnecting = false;
    config.reconnectAttempts = 0;

    if (config.reconnectTimer) {
        clearTimeout(config.reconnectTimer);
        config.reconnectTimer = null;
    }

    if (config.dotNetRef) {
        config.dotNetRef.invokeMethodAsync('OnConnectionStateChanged', 'connected');
    }
}

function handleClose(config, event) {
    console.log(`[MSE ${config.videoElementId}] WebSocket disconnected:`, event.code, event.reason);

    if (config.mediaSource) {
        if (config.mediaSource.readyState === 'open') {
            config.mediaSource.endOfStream();
        }
        if (config.videoElement && config.videoElement.src) {
            URL.revokeObjectURL(config.videoElement.src);
            config.videoElement.src = '';
            config.videoElement.load();
        }
        config.mediaSource = null;
        config.sourceBuffer = null;
    }

    config.isReconnecting = true;
    config.frameQueue = [];
    config.firstMessage = true;

    if (config.dotNetRef) {
        config.dotNetRef.invokeMethodAsync('OnConnectionStateChanged', 'disconnected');
    }

    scheduleReconnect(config);
}

function handleError(config, error) {
    console.error(`[MSE ${config.videoElementId}] WebSocket error:`, error);

    if (config.dotNetRef) {
        config.dotNetRef.invokeMethodAsync('OnServerError', 'WebSocket error');
    }

    if (!config.isReconnecting && config.shouldReconnect) {
        config.isReconnecting = true;
        scheduleReconnect(config);
    }
}

function scheduleReconnect(config) {
    if (!config.shouldReconnect) {
        console.log(`[MSE ${config.videoElementId}] Reconnect disabled`);
        return;
    }

    if (config.reconnectAttempts >= config.maxReconnectAttempts) {
        console.warn(`[MSE ${config.videoElementId}] Max reconnect attempts reached`);
        if (config.dotNetRef) {
            config.dotNetRef.invokeMethodAsync('OnConnectionStateChanged', 'failed');
        }
        return;
    }

    const delay = config.reconnectAttempts < config.reconnectTimeouts.length
        ? config.reconnectTimeouts[config.reconnectAttempts]
        : config.reconnectTimeouts[config.reconnectTimeouts.length - 1];

    config.reconnectAttempts++;
    console.log(`[MSE ${config.videoElementId}] Scheduling reconnect in ${delay}ms (attempt ${config.reconnectAttempts})`);

    if (config.dotNetRef) {
        config.dotNetRef.invokeMethodAsync('OnConnectionStateChanged', 'reconnecting');
    }

    config.reconnectTimer = setTimeout(() => {
        if (config.shouldReconnect && !config.isStopping) {
            connect(config);
        }
    }, delay);
}

function handleMessage(config, event) {
    if (!config.shouldReconnect) return;

    if (config.firstMessage) {
        config.firstMessage = false;
        const moov = event.data;
        const mp4box = new MP4Box();
        mp4box.onReady = (info) => demuxMoov(config, info);
        moov.fileStart = 0;
        mp4box.appendBuffer(moov);
    }

    config.frameQueue.push(event.data);

    if (!config.sourceBuffer || config.sourceBuffer.updating) return;

    if (config.frameQueue.length === 1) {
        config.sourceBuffer.appendBuffer(config.frameQueue.shift());
    } else {
        let totalLength = 0;
        for (const buf of config.frameQueue) {
            totalLength += buf.byteLength;
        }

        const combined = new Uint8Array(totalLength);
        let offset = 0;
        for (const buf of config.frameQueue) {
            combined.set(new Uint8Array(buf), offset);
            offset += buf.byteLength;
        }

        config.sourceBuffer.appendBuffer(combined.buffer);
        config.frameQueue.length = 0;
    }
}

function demuxMoov(config, info) {
    const codecs = info.tracks.map(t => t.codec);
    console.log(`[MSE ${config.videoElementId}] Codecs detected:`, codecs);

    const videoEl = config.videoElement;
    if (!videoEl) {
        console.error(`[MSE ${config.videoElementId}] Video element not found`);
        return;
    }

    const videoCodec = codecs.find(c => /^(avc1|hev1|hvc1|vp09|av01|mp4v)/.test(c));
    if (!videoCodec) {
        console.warn(`[MSE ${config.videoElementId}] No valid video codec found`);
        if (config.dotNetRef) {
            config.dotNetRef.invokeMethodAsync('OnServerError', 'No valid video codec found');
        }
        return;
    }

    const codecString = `video/mp4; codecs="${videoCodec}"`;
    if (videoEl.canPlayType(codecString) !== 'probably' && videoEl.canPlayType(codecString) !== 'maybe') {
        console.warn(`[MSE ${config.videoElementId}] Codec not supported:`, videoCodec);
        if (config.dotNetRef) {
            config.dotNetRef.invokeMethodAsync('OnServerError', `Codec not supported: ${videoCodec}`);
        }
        return;
    }

    config.mediaSource = new MediaSource();
    videoEl.src = URL.createObjectURL(config.mediaSource);

    config.mediaSource.onsourceopen = () => {
        config.sourceBuffer = config.mediaSource.addSourceBuffer(codecString);
        config.sourceBuffer.mode = 'sequence';

        autoAdjustPlaybackPosition(config, videoEl);

        console.log(`[MSE ${config.videoElementId}] MediaSource opened with codec: ${videoCodec}`);
    };
}

function autoAdjustPlaybackPosition(config, video) {
    let prePos = 0;

    config.sourceBuffer.onupdateend = () => {
        const pos = video.currentTime;
        const buffered = video.buffered;

        if (buffered.length > 0) {
            const start = buffered.start(0);
            const end = buffered.end(buffered.length - 1);

            if (pos < start || pos > end) {
                video.currentTime = start;
            }

            if (pos - prePos !== 0 && end - pos > 3) {
                video.currentTime = end;
            }

            for (let i = 0; i < buffered.length - 1; i++) {
                if (!config.sourceBuffer.updating) {
                    config.sourceBuffer.remove(buffered.start(i), buffered.end(i));
                }
            }

            if (pos - start > 10 && !config.sourceBuffer.updating) {
                config.sourceBuffer.remove(0, pos - 3);
            }

            if (end - pos > 10 && !config.sourceBuffer.updating) {
                config.sourceBuffer.remove(0, end - 3);
            }
        }

        prePos = pos;

        // Auto-play when we have data
        if (video.paused && video.readyState >= 2) {
            video.play().catch((e) => {
                console.warn(`[MSE ${config.videoElementId}] Autoplay failed:`, e);
            });
        }
    };
}

export function stop(videoElementId) {
    const config = msePlayers.get(videoElementId);
    if (!config) return;

    console.log(`[MSE ${videoElementId}] Stopping player`);

    config.shouldReconnect = false;

    if (config.reconnectTimer) {
        clearTimeout(config.reconnectTimer);
        config.reconnectTimer = null;
    }

    if (config.ws) {
        config.ws.onopen = null;
        config.ws.onclose = null;
        config.ws.onerror = null;
        config.ws.onmessage = null;
        if (config.ws.readyState === WebSocket.CONNECTING || config.ws.readyState === WebSocket.OPEN) {
            config.ws.close();
        }
        config.ws = null;
    }

    if (config.mediaSource) {
        try {
            if (config.sourceBuffer) {
                config.sourceBuffer.onupdateend = null;
                config.sourceBuffer = null;
            }
            if (config.videoElement && config.videoElement.src) {
                URL.revokeObjectURL(config.videoElement.src);
                config.videoElement.src = '';
            }
            config.mediaSource = null;
        } catch (e) {
            console.warn(`[MSE ${videoElementId}] Error cleaning up MediaSource:`, e);
        }
    }

    config.reconnectAttempts = 0;
    config.isReconnecting = false;
    config.frameQueue = [];
    config.firstMessage = true;

    msePlayers.delete(videoElementId);
}

export function setMuted(videoElementId, muted) {
    const config = msePlayers.get(videoElementId);
    if (config?.videoElement) {
        config.videoElement.muted = muted;
    }
}

export function requestFullscreen(videoElementId) {
    const config = msePlayers.get(videoElementId);
    if (config?.videoElement) {
        const el = config.videoElement;
        if (el.requestFullscreen) {
            el.requestFullscreen();
        } else if (el.webkitRequestFullscreen) {
            el.webkitRequestFullscreen();
        }
    }
}
