import assert from 'node:assert/strict';
import test from 'node:test';
import { initWebGpu } from '../../src/graphics/Aibou.Rhi.WebGpu/wwwroot/resources.js';
import { state } from '../../src/graphics/Aibou.Rhi.WebGpu/wwwroot/state.js';
import { getOrCreateLightingGroup2BindGroup } from '../../src/graphics/Aibou.Rhi.WebGpu/wwwroot/bind-groups.js';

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
