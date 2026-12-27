// Browser WebAudio backend module for Aibou.Audio.WebAudio ([JSImport] target)
let audioCtx = null;
let masterGain = null;
let masterVolumeValue = 1.0;
let gestureHooked = false;
const soundBuffers = new Map();
const activeVoices = new Map();
const pcmStreams = new Map();
let nextPcmStreamId = 1;
function ensureContext() {
    if (!audioCtx && typeof AudioContext !== 'undefined') {
        audioCtx = new AudioContext();
        masterGain = audioCtx.createGain();
        masterGain.gain.value = masterVolumeValue;
        masterGain.connect(audioCtx.destination);
    }
    if (audioCtx && audioCtx.state === 'suspended' && !gestureHooked && typeof window !== 'undefined') {
        gestureHooked = true;
        const resumeOnGesture = () => {
            if (audioCtx && audioCtx.state === 'suspended') {
                audioCtx.resume().catch(() => { });
            }
            window.removeEventListener('pointerdown', resumeOnGesture, true);
            window.removeEventListener('keydown', resumeOnGesture, true);
            gestureHooked = false;
        };
        window.addEventListener('pointerdown', resumeOnGesture, true);
        window.addEventListener('keydown', resumeOnGesture, true);
    }
    return audioCtx;
}
export function initAudio() {
    ensureContext();
}
export function loadSound(soundId, sampleRate, channels, interleavedFloat32) {
    const totalSamples = interleavedFloat32.length;
    if (!Number.isSafeInteger(channels) || channels <= 0 || totalSamples === 0 || totalSamples % channels !== 0) {
        throw new RangeError(`Expected complete audio frames: ${totalSamples} samples for ${channels} channels`);
    }
    const ctx = ensureContext();
    if (!ctx || sampleRate <= 0)
        return;
    const frameCount = totalSamples / channels;
    const audioBuffer = ctx.createBuffer(channels, frameCount, sampleRate);
    for (let ch = 0; ch < channels; ch++) {
        const channelData = audioBuffer.getChannelData(ch);
        for (let i = 0; i < frameCount; i++) {
            channelData[i] = interleavedFloat32[i * channels + ch] ?? 0;
        }
    }
    soundBuffers.set(soundId, audioBuffer);
}
export function unloadSound(soundId) {
    for (const [slot, voice] of Array.from(activeVoices.entries())) {
        if (voice.soundId === soundId) {
            stopVoice(slot);
        }
    }
    soundBuffers.delete(soundId);
}
export function playVoice(slot, soundId, volume, pitch, loop, spatial, x, y, z, minDistance, maxDistance, pan = 0.0) {
    const ctx = ensureContext();
    if (!ctx || !masterGain)
        return;
    stopVoice(slot);
    const buffer = soundBuffers.get(soundId);
    if (!buffer)
        return;
    if (ctx.state === 'suspended') {
        ctx.resume().catch(() => { });
    }
    const source = ctx.createBufferSource();
    source.buffer = buffer;
    source.loop = Boolean(loop);
    source.playbackRate.value = Math.max(0.125, Math.min(4.0, pitch));
    const gain = ctx.createGain();
    gain.gain.value = Math.max(0.0, Math.min(4.0, volume));
    let panner = null;
    if (spatial && typeof ctx.createPanner === 'function') {
        panner = ctx.createPanner();
        panner.panningModel = 'HRTF';
        panner.distanceModel = 'linear';
        panner.refDistance = Math.max(0.01, minDistance);
        panner.maxDistance = Math.max(panner.refDistance + 0.01, maxDistance);
        panner.positionX.value = x;
        panner.positionY.value = y;
        panner.positionZ.value = z;
        source.connect(gain);
        gain.connect(panner);
        panner.connect(masterGain);
    }
    else if (!spatial && pan !== 0.0 && typeof ctx.createStereoPanner === 'function') {
        const stereoPanner = ctx.createStereoPanner();
        stereoPanner.pan.value = Math.max(-1.0, Math.min(1.0, pan));
        source.connect(gain);
        gain.connect(stereoPanner);
        stereoPanner.connect(masterGain);
    }
    else {
        source.connect(gain);
        gain.connect(masterGain);
    }
    const record = { soundId, source, gain, panner };
    activeVoices.set(slot, record);
    source.onended = () => {
        if (activeVoices.get(slot) === record) {
            activeVoices.delete(slot);
        }
    };
    source.start(0);
}
export function stopVoice(slot) {
    const record = activeVoices.get(slot);
    if (!record)
        return;
    activeVoices.delete(slot);
    try {
        record.source.onended = null;
        record.source.stop();
        record.source.disconnect();
    }
    catch {
        // Ignore already-stopped nodes.
    }
}
export function setVoicePosition(slot, x, y, z) {
    const record = activeVoices.get(slot);
    if (!record || !record.panner)
        return;
    record.panner.positionX.value = x;
    record.panner.positionY.value = y;
    record.panner.positionZ.value = z;
}
export function setListener(px, py, pz, fx, fy, fz, ux, uy, uz) {
    const ctx = ensureContext();
    if (!ctx || !ctx.listener)
        return;
    const listener = ctx.listener;
    if (listener.positionX) {
        listener.positionX.value = px;
        listener.positionY.value = py;
        listener.positionZ.value = pz;
        listener.forwardX.value = fx;
        listener.forwardY.value = fy;
        listener.forwardZ.value = fz;
        listener.upX.value = ux;
        listener.upY.value = uy;
        listener.upZ.value = uz;
    }
}
export function setMasterVolume(volume) {
    masterVolumeValue = Math.max(0.0, Math.min(4.0, volume));
    if (masterGain) {
        masterGain.gain.value = masterVolumeValue;
    }
}
export function shutdownAudio() {
    for (const slot of Array.from(activeVoices.keys())) {
        stopVoice(slot);
    }
    soundBuffers.clear();
    for (const streamId of Array.from(pcmStreams.keys())) {
        destroyPcmStream(streamId);
    }
}

export function createPcmStream(sampleRate, channels, bufferSamples) {
    if (!Number.isSafeInteger(sampleRate) || sampleRate <= 0 ||
        !Number.isSafeInteger(channels) || channels <= 0 ||
        !Number.isSafeInteger(bufferSamples) || bufferSamples < channels) {
        throw new RangeError('Invalid PCM stream format or capacity');
    }
    const id = nextPcmStreamId++;
    pcmStreams.set(id, {
        sampleRate,
        channels,
        capacity: bufferSamples - (bufferSamples % channels),
        volume: 1,
        nextTime: 0,
        sources: new Set()
    });
    return id;
}

export function submitPcmStream(streamId, interleavedFloat32) {
    const stream = pcmStreams.get(streamId);
    const ctx = ensureContext();
    if (!stream || !ctx || !masterGain) return 0;
    const channels = stream.channels;
    const available = Math.max(0, stream.capacity - getPcmStreamQueuedSamples(streamId));
    const accepted = Math.min(
        interleavedFloat32.length - (interleavedFloat32.length % channels),
        available - (available % channels));
    if (accepted === 0) return 0;
    if (ctx.state === 'suspended') ctx.resume().catch(() => { });

    const frames = accepted / channels;
    const audioBuffer = ctx.createBuffer(channels, frames, stream.sampleRate);
    for (let channel = 0; channel < channels; channel++) {
        const output = audioBuffer.getChannelData(channel);
        for (let frame = 0; frame < frames; frame++) {
            const value = interleavedFloat32[frame * channels + channel] ?? 0;
            output[frame] = Number.isFinite(value) ? Math.max(-1, Math.min(1, value)) : 0;
        }
    }
    const source = ctx.createBufferSource();
    source.buffer = audioBuffer;
    const gain = ctx.createGain();
    gain.gain.value = stream.volume;
    source.connect(gain);
    gain.connect(masterGain);
    const startTime = Math.max(ctx.currentTime + 0.01, stream.nextTime);
    stream.nextTime = startTime + frames / stream.sampleRate;
    stream.sources.add(source);
    source.onended = () => stream.sources.delete(source);
    source.start(startTime);
    return accepted;
}

export function getPcmStreamQueuedSamples(streamId) {
    const stream = pcmStreams.get(streamId);
    const ctx = ensureContext();
    if (!stream || !ctx) return 0;
    const remainingFrames = Math.max(0, Math.ceil((stream.nextTime - ctx.currentTime) * stream.sampleRate));
    return Math.min(stream.capacity, remainingFrames * stream.channels);
}

export function setPcmStreamVolume(streamId, volume) {
    const stream = pcmStreams.get(streamId);
    if (stream) stream.volume = Math.max(0, Math.min(4, volume));
}

export function resetPcmStream(streamId) {
    const stream = pcmStreams.get(streamId);
    if (!stream) return;
    for (const source of stream.sources) {
        try {
            source.onended = null;
            source.stop();
            source.disconnect();
        } catch { }
    }
    stream.sources.clear();
    stream.nextTime = 0;
}

export function destroyPcmStream(streamId) {
    resetPcmStream(streamId);
    pcmStreams.delete(streamId);
}
