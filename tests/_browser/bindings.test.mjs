import assert from 'node:assert/strict';
import test from 'node:test';
import { copyMemoryViewToScratch, createBuffer, initWebGpu, writeBuffer } from '../../src/graphics/Aibou.RHI.WebGpu/wwwroot/resources.js';
import { loadSound } from '../../src/audio/Aibou.Audio.WebAudio/wwwroot/aibou-audio.js';
import { state } from '../../src/graphics/Aibou.RHI.WebGpu/wwwroot/state.js';
import { getOrCreateLightingGroup2BindGroup } from '../../src/graphics/Aibou.RHI.WebGpu/wwwroot/bind-groups.js';
import { warmupPipelines } from '../../src/graphics/Aibou.RHI.WebGpu/wwwroot/pipelines.js';

test('pipeline warmup propagates async initialization failures and permits retry', async () => {
    await assert.rejects(warmupPipelines(async () => {
        await new Promise(resolve => setImmediate(resolve));
        throw new Error('initialization failed');
    }), /initialization failed/);
    await warmupPipelines(() => {});
});

test('scratch copies reject invalid byte counts before touching memory', () => {
    for (const byteLength of [-1, 1.5, NaN]) {
        assert.throws(() => copyMemoryViewToScratch({ byteLength, copyTo: assert.fail }, true), RangeError);
    }
});

test('buffer alignment does not wrap at the signed integer boundary', () => {
    const prior = state.gpuDevice;
    const usage = globalThis.GPUBufferUsage;
    globalThis.GPUBufferUsage = { COPY_DST: 1, COPY_SRC: 2 };
    const handle = 42;
    const limit = 2 ** 31 + 16;
    let writes = 0;
    state.gpuDevice = { limits: { maxBufferSize: limit }, createBuffer: desc => desc,
        queue: { writeBuffer() { writes++; } } };
    try {
        createBuffer(handle, limit - 1, 0);
        assert.equal(state.bufferSizes.get(handle), limit);
        assert.throws(() => createBuffer(handle, limit + 1, 0), RangeError);
        const word = { byteLength: 4, copyTo() {} };
        writeBuffer(handle, word, limit - 4);
        assert.throws(() => writeBuffer(handle, word, limit), RangeError);
        assert.throws(() => writeBuffer(handle, word, 1), RangeError);
        assert.equal(writes, 1);
    } finally {
        state.gpuDevice = prior;
        globalThis.GPUBufferUsage = usage;
        state.buffers.delete(handle);
        state.bufferSizes.delete(handle);
    }
});

test('audio requires a positive number of complete interleaved frames', () => {
    assert.throws(() => loadSound(1, 48000, 2, []), RangeError);
    assert.throws(() => loadSound(1, 48000, 2, [0, 0, 0]), RangeError);
});

test('sprite mirrors and lighting depth bind the resources emitted by the device', async () => {
    globalThis.GPUTextureUsage = { RENDER_ATTACHMENT: 1, COPY_SRC: 2, COPY_DST: 4, TEXTURE_BINDING: 8 };
    globalThis.GPUShaderStage = { VERTEX: 1, FRAGMENT: 2 };
    globalThis.GPUBufferUsage = { UNIFORM: 1, STORAGE: 2, VERTEX: 4, INDEX: 8, COPY_DST: 16 };
    const descriptor = value => value;
    const device = {
        createBindGroup: descriptor, createBindGroupLayout: descriptor,
        createPipelineLayout: descriptor, createSampler: descriptor, createBuffer: descriptor,
        createTexture: desc => ({ createView: () => ({ format: desc.format }) }),
        createCommandEncoder: () => ({ beginRenderPass: () => ({ end() {} }), finish() {} }),
        queue: { writeTexture() {}, writeBuffer() {}, submit() {} }
    };
    Object.defineProperty(navigator, 'gpu', { value: {
        requestAdapter: async () => ({ features: new Set(), requestDevice: async () => device }),
        getPreferredCanvasFormat: () => 'bgra8unorm'
    } });
    await initWebGpu({ width: 32, height: 32, getContext: () => ({ configure() {} }) });
    const bound = (group, slot) => group.entries.find(entry => entry.binding === slot).resource;
    for (const [slot, filter] of [[5, 'linear'], [6, 'nearest']]) {
        const sampler = bound(state.defaultWhiteTextureBindGroup, slot);
        assert.equal(sampler.minFilter, filter);
        assert.equal(sampler.addressModeU, 'mirror-repeat');
        assert.equal(sampler.addressModeV, 'mirror-repeat');
    }
    const lighting = depth => getOrCreateLightingGroup2BindGroup(0, 0, 0, depth, 0, 0);
    assert.equal(bound(lighting(0), 5), state.defaultZeroRgba16fView);
    const depthView = {};
    state.textureViews.set(17, depthView);
    assert.equal(bound(lighting(17), 5), depthView);
});
