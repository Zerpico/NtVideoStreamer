// WebRTC Player for NtStreamer
// Handles WebRTC connection and video playback

let peerConnections = new Map();

export function start(videoElementId, channelPath, wsUrl) {
    if (peerConnections.has(videoElementId)) {
        console.warn(`Player already exists for ${videoElementId}`);
        return;
    }

    const videoElement = document.getElementById(videoElementId);
    if (!videoElement) {
        console.error(`Video element ${videoElementId} not found`);
        return;
    }

    const pc = new RTCPeerConnection({
        iceServers: []
    });

    const state = {
        pc: pc,
        ws: null,
        videoElement: videoElement,
        pendingCandidates: [],
        remoteDescriptionSet: false
    };

    peerConnections.set(videoElementId, state);

    pc.ontrack = (event) => {
        console.log('Track received:', event.track.kind, event.track.id);
        if (event.streams && event.streams[0]) {
            videoElement.srcObject = event.streams[0];
        } else {
            if (!videoElement.srcObject) {
                videoElement.srcObject = new MediaStream();
            }
            videoElement.srcObject.addTrack(event.track);
        }
        videoElement.play().catch(e => console.warn('Autoplay blocked:', e));
    };

    pc.onicecandidate = (event) => {
        if (event.candidate && state.ws && state.ws.readyState === WebSocket.OPEN) {
            state.ws.send(JSON.stringify({
                type: 'ice-candidate',
                candidate: event.candidate.candidate,
                sdpMid: event.candidate.sdpMid,
                sdpMLineIndex: event.candidate.sdpMLineIndex
            }));
        }
    };

    pc.onconnectionstatechange = () => {
        console.log('Connection state:', pc.connectionState);
        if (pc.connectionState === 'failed' || pc.connectionState === 'disconnected') {
            stop(videoElementId);
        }
    };

    pc.oniceconnectionstatechange = () => {
        console.log('ICE connection state:', pc.iceConnectionState);
    };

    pc.addTransceiver('video', { direction: 'recvonly' });
    pc.addTransceiver('audio', { direction: 'recvonly' });

    const ws = new WebSocket(wsUrl);
    state.ws = ws;

    ws.onopen = async () => {
        console.log('WebSocket connected');
        
        const offer = await pc.createOffer();
        await pc.setLocalDescription(offer);
        
        console.log('Sending offer, SDP length:', offer.sdp.length);
        ws.send(JSON.stringify({
            type: 'offer',
            sdp: offer.sdp
        }));
    };

    ws.onmessage = async (event) => {
        const msg = JSON.parse(event.data);
        console.log('Received:', msg.type);

        if (msg.type === 'answer') {
            try {
                await pc.setRemoteDescription({
                    type: 'answer',
                    sdp: msg.sdp
                });
                state.remoteDescriptionSet = true;
                
                for (const candidate of state.pendingCandidates) {
                    try {
                        await pc.addIceCandidate(candidate);
                    } catch (e) {
                        console.warn('Failed to add buffered ICE candidate:', e);
                    }
                }
                state.pendingCandidates = [];
                console.log('Remote description set, pending candidates applied');
            } catch (e) {
                console.error('Failed to set remote description:', e);
            }
        } else if (msg.type === 'ice-candidate') {
            const candidate = {
                candidate: msg.candidate,
                sdpMid: msg.sdpMid,
                sdpMLineIndex: msg.sdpMLineIndex
            };
            
            if (state.remoteDescriptionSet) {
                try {
                    await pc.addIceCandidate(candidate);
                } catch (e) {
                    console.warn('Failed to add ICE candidate:', e);
                }
            } else {
                console.log('Buffering ICE candidate (waiting for answer)');
                state.pendingCandidates.push(candidate);
            }
        } else if (msg.type === 'error') {
            console.error('Server error:', msg.message);
            stop(videoElementId);
        }
    };

    ws.onerror = (error) => {
        console.error('WebSocket error:', error);
        stop(videoElementId);
    };

    ws.onclose = () => {
        console.log('WebSocket closed');
    };
}

export function stop(videoElementId) {
    const state = peerConnections.get(videoElementId);
    if (!state) {
        return;
    }

    if (state.ws) {
        state.ws.close();
    }

    if (state.pc) {
        state.pc.close();
    }

    if (state.videoElement) {
        state.videoElement.srcObject = null;
    }

    peerConnections.delete(videoElementId);
    console.log(`Player stopped for ${videoElementId}`);
}
