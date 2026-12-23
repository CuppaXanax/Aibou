// Browser WebAudio backend module for Aibou.Audio.WebAudio ([JSImport] target)

let audioCtx: AudioContext | null = null;
let masterGain: GainNode | null = null;
let masterVolumeValue = 1.0;
let gestureHooked = false;

const soundBuffers = new Map<number, AudioBuffer>();
interface Voice {
    soundId: number;
    source: AudioBufferSourceNode;
    gain: GainNode;
    panner: PannerNode | null;
}
const activeVoices = new Map<number, Voice>();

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
                audioCtx.resume().catch(() => {});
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

export function loadSound(soundId: number, sampleRate: number, channels: number, interleavedFloat32: readonly number[]) {
    const totalSamples = interleavedFloat32.length;
    if (!Number.isSafeInteger(channels) || channels <= 0 || totalSamples === 0 || totalSamples % channels !== 0) {
        throw new RangeError(`Expected complete audio frames: ${totalSamples} samples for ${channels} channels`);
    }
    const ctx = ensureContext();
    if (!ctx || sampleRate <= 0) return;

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

export function unloadSound(soundId: number) {
    for (const [slot, voice] of Array.from(activeVoices.entries())) {
        if (voice.soundId === soundId) {
            stopVoice(slot);
        }
    }
    soundBuffers.delete(soundId);
}

export function playVoice(slot: number, soundId: number, volume: number, pitch: number, loop: boolean, spatial: boolean, x: number, y: number, z: number, minDistance: number, maxDistance: number, pan = 0.0) {
    const ctx = ensureContext();
    if (!ctx || !masterGain) return;

    stopVoice(slot);

    const buffer = soundBuffers.get(soundId);
    if (!buffer) return;

    if (ctx.state === 'suspended') {
        ctx.resume().catch(() => {});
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
    } else if (!spatial && pan !== 0.0 && typeof ctx.createStereoPanner === 'function') {
        const stereoPanner = ctx.createStereoPanner();
        stereoPanner.pan.value = Math.max(-1.0, Math.min(1.0, pan));
        source.connect(gain);
        gain.connect(stereoPanner);
        stereoPanner.connect(masterGain);
    } else {
        source.connect(gain);
        gain.connect(masterGain);
    }

    const record: Voice = { soundId, source, gain, panner };
    activeVoices.set(slot, record);
    source.onended = () => {
        if (activeVoices.get(slot) === record) {
            activeVoices.delete(slot);
        }
    };
    source.start(0);
}

export function stopVoice(slot: number) {
    const record = activeVoices.get(slot);
    if (!record) return;
    activeVoices.delete(slot);
    try {
        record.source.onended = null;
        record.source.stop();
        record.source.disconnect();
    } catch {
        // Ignore already-stopped nodes.
    }
}

export function setVoicePosition(slot: number, x: number, y: number, z: number) {
    const record = activeVoices.get(slot);
    if (!record || !record.panner) return;
    record.panner.positionX.value = x;
    record.panner.positionY.value = y;
    record.panner.positionZ.value = z;
}

export function setListener(px: number, py: number, pz: number, fx: number, fy: number, fz: number, ux: number, uy: number, uz: number) {
    const ctx = ensureContext();
    if (!ctx || !ctx.listener) return;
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

export function setMasterVolume(volume: number) {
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
}
