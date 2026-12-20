const peers = new Map();
let interop;

async function exports() {
    if (interop)
        return interop;
    const runtime = globalThis.getDotnetRuntime?.(0);
    if (!runtime)
        throw new Error('The .NET browser runtime is unavailable.');
    const assembly = await runtime.getAssemblyExports('Aibou.Networking.Web');
    interop = assembly?.Aibou?.Networking?.Web?.BrowserWebRtcNetTransport;
    if (!interop)
        throw new Error('Aibou.Networking.Web exports are unavailable.');
    return interop;
}

export function createPeer(handle, iceServersJson, relayOnly) {
    if (peers.has(handle))
        throw new Error('A WebRTC peer already exists for this handle.');
    const pc = new RTCPeerConnection({
        iceServers: JSON.parse(iceServersJson),
        iceTransportPolicy: relayOnly ? 'relay' : 'all'
    });
    const state = { pc, channels: new Map(), pendingCandidates: [], channelsCreated: false };
    peers.set(handle, state);
    pc.onconnectionstatechange = async () => {
        const api = await exports();
        if (pc.connectionState === 'connected')
            api.OnPeerState(handle, 1);
        else if (pc.connectionState === 'disconnected')
            api.OnPeerState(handle, 3);
        else if (['failed', 'closed'].includes(pc.connectionState))
            api.OnPeerState(handle, 2);
    };
    pc.onicecandidate = async event => {
        if (!event.candidate)
            return;
        const api = await exports();
        api.OnLocalSignal(handle, 2, event.candidate.candidate, event.candidate.sdpMid ?? '');
    };
    pc.ondatachannel = event => attachChannel(handle, state, event.channel);
}

function attachChannel(handle, state, channel) {
    const index = Number(channel.label);
    if (!Number.isInteger(index) || index < 0 || index > 2)
        return;
    const existing = state.channels.get(index);
    if (existing && existing !== channel)
        return;
    state.channels.set(index, channel);
    channel.binaryType = 'arraybuffer';
    channel.onopen = async () => (await exports()).OnChannelOpen(handle, index);
    channel.onclose = async () => (await exports()).OnPeerState(handle, 2);
    channel.onmessage = async event => {
        if (!(event.data instanceof ArrayBuffer))
            return;
        const api = await exports();
        api.OnData(handle, index, Array.from(new Uint8Array(event.data)));
    };
}

export function createOffer(handle) {
    const state = peers.get(handle);
    if (!state)
        throw new Error('Unknown WebRTC peer.');
    if (!state.channelsCreated) {
        for (let channel = 0; channel < 3; channel++) {
            const options = channel === 0 ? { ordered: false, maxRetransmits: 0 } : { ordered: true };
            attachChannel(handle, state, state.pc.createDataChannel(String(channel), options));
        }
        state.channelsCreated = true;
    }
    state.pc.createOffer().then(async offer => {
        await state.pc.setLocalDescription(offer);
        const api = await exports();
        api.OnLocalSignal(handle, 0, offer.sdp, offer.type);
    });
}

export function setRemoteDescription(handle, type, sdp) {
    const state = peers.get(handle);
    if (!state)
        throw new Error('Unknown WebRTC peer.');
    state.pc.setRemoteDescription({ type, sdp }).then(async () => {
        for (const candidate of state.pendingCandidates)
            await state.pc.addIceCandidate(candidate);
        state.pendingCandidates.length = 0;
        if (type === 'offer') {
            const answer = await state.pc.createAnswer();
            await state.pc.setLocalDescription(answer);
            const api = await exports();
            api.OnLocalSignal(handle, 1, answer.sdp, answer.type);
        }
    }).catch(error => console.error('WebRTC remote description failed', error));
}

export function addIceCandidate(handle, candidate, sdpMid) {
    const state = peers.get(handle);
    if (!state)
        throw new Error('Unknown WebRTC peer.');
    const init = { candidate, sdpMid: sdpMid || null };
    if (!state.pc.remoteDescription) {
        state.pendingCandidates.push(init);
        return;
    }
    state.pc.addIceCandidate(init).catch(error => console.error('WebRTC ICE candidate rejected', error));
}

export function send(handle, channel, bytes) {
    const dataChannel = peers.get(handle)?.channels.get(channel);
    if (!dataChannel || dataChannel.readyState !== 'open' || dataChannel.bufferedAmount > 1024 * 1024)
        return false;
    dataChannel.send(new Uint8Array(bytes));
    return true;
}

export function close(handle) {
    const state = peers.get(handle);
    if (!state)
        return;
    peers.delete(handle);
    for (const channel of state.channels.values())
        channel.close();
    state.pc.close();
}
