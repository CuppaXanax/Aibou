import { state } from './state.js';
import { FORMAT_MAP } from './formats.js';
import type { MemoryView } from './types.js';

const CUBE_VERTS = new Float32Array([
    -0.5,-0.5, 0.5,  0, 0, 1,   0.5,-0.5, 0.5,  0, 0, 1,   0.5, 0.5, 0.5,  0, 0, 1,  -0.5, 0.5, 0.5,  0, 0, 1,
     0.5,-0.5,-0.5,  0, 0,-1,  -0.5,-0.5,-0.5,  0, 0,-1,  -0.5, 0.5,-0.5,  0, 0,-1,   0.5, 0.5,-0.5,  0, 0,-1,
     0.5,-0.5, 0.5,  1, 0, 0,   0.5,-0.5,-0.5,  1, 0, 0,   0.5, 0.5,-0.5,  1, 0, 0,   0.5, 0.5, 0.5,  1, 0, 0,
    -0.5,-0.5,-0.5, -1, 0, 0,  -0.5,-0.5, 0.5, -1, 0, 0,  -0.5, 0.5, 0.5, -1, 0, 0,  -0.5, 0.5,-0.5, -1, 0, 0,
    -0.5, 0.5, 0.5,  0, 1, 0,   0.5, 0.5, 0.5,  0, 1, 0,   0.5, 0.5,-0.5,  0, 1, 0,  -0.5, 0.5,-0.5,  0, 1, 0,
    -0.5,-0.5,-0.5,  0,-1, 0,   0.5,-0.5,-0.5,  0,-1, 0,   0.5,-0.5, 0.5,  0,-1, 0,  -0.5,-0.5, 0.5,  0,-1, 0,
]);

const CUBE_INDICES = new Uint16Array([
     0, 1, 2,  0, 2, 3,
     4, 5, 6,  4, 6, 7,
     8, 9,10,  8,10,11,
    12,13,14, 12,14,15,
    16,17,18, 16,18,19,
    20,21,22, 20,22,23,
]);

export async function initWebGpu(canvas: HTMLCanvasElement) {
    if (!navigator.gpu) {
        throw new Error('WebGPU is not supported in this browser. Try Chrome, Edge, or Chromium 113+.');
    }

    state.gpuAdapter = await navigator.gpu.requestAdapter({ powerPreference: 'high-performance' });
    if (!state.gpuAdapter) {
        state.gpuAdapter = await navigator.gpu.requestAdapter({ forceFallbackAdapter: true });
    }
    if (!state.gpuAdapter) throw new Error('No WebGPU adapter found.');

    state.supportsTextureCompressionBc = state.gpuAdapter.features.has('texture-compression-bc');
    state.gpuDevice = await state.gpuAdapter.requestDevice({
        requiredFeatures: state.supportsTextureCompressionBc ? ['texture-compression-bc'] : [],
    });
    state.gpuContext = canvas.getContext('webgpu');
    if (!state.gpuContext) throw new Error('Could not acquire a WebGPU canvas context.');
    state.canvasFormat = navigator.gpu.getPreferredCanvasFormat();
    state.canvasWidth = canvas.width;
    state.canvasHeight = canvas.height;

    state.gpuContext.configure({
        device: state.gpuDevice,
        format: state.canvasFormat,
        alphaMode: 'opaque',
        usage: GPUTextureUsage.RENDER_ATTACHMENT | GPUTextureUsage.COPY_SRC | GPUTextureUsage.COPY_DST
    });
    recreateFallbackDepthTexture();

    state.linearSampler = state.gpuDevice.createSampler({ magFilter: 'linear', minFilter: 'linear' });
    state.pointClampSampler = state.gpuDevice.createSampler({
        magFilter: 'nearest',
        minFilter: 'nearest',
        addressModeU: 'clamp-to-edge',
        addressModeV: 'clamp-to-edge',
    });
    state.linearClampSampler = state.gpuDevice.createSampler({
        magFilter: 'linear',
        minFilter: 'linear',
        addressModeU: 'clamp-to-edge',
        addressModeV: 'clamp-to-edge',
    });
    state.linearWrapSampler = state.gpuDevice.createSampler({
        magFilter: 'linear',
        minFilter: 'linear',
        addressModeU: 'repeat',
        addressModeV: 'repeat',
    });
    state.pointWrapSampler = state.gpuDevice.createSampler({
        magFilter: 'nearest',
        minFilter: 'nearest',
        addressModeU: 'repeat',
        addressModeV: 'repeat',
    });
    state.linearMirrorSampler = state.gpuDevice.createSampler({
        magFilter: 'linear',
        minFilter: 'linear',
        addressModeU: 'mirror-repeat',
        addressModeV: 'mirror-repeat',
    });
    state.pointMirrorSampler = state.gpuDevice.createSampler({
        magFilter: 'nearest',
        minFilter: 'nearest',
        addressModeU: 'mirror-repeat',
        addressModeV: 'mirror-repeat',
    });

    state.mainGroup0Layout = state.gpuDevice.createBindGroupLayout({
        entries: [
            { binding: 0, visibility: GPUShaderStage.VERTEX | GPUShaderStage.FRAGMENT, buffer: { type: 'uniform', hasDynamicOffset: true } },
            { binding: 1, visibility: GPUShaderStage.VERTEX | GPUShaderStage.FRAGMENT, buffer: { type: 'uniform', hasDynamicOffset: true } },
            { binding: 2, visibility: GPUShaderStage.VERTEX, buffer: { type: 'read-only-storage', hasDynamicOffset: true } },
            { binding: 3, visibility: GPUShaderStage.VERTEX, buffer: { type: 'read-only-storage', hasDynamicOffset: true } },
            { binding: 4, visibility: GPUShaderStage.VERTEX | GPUShaderStage.FRAGMENT, buffer: { type: 'uniform', hasDynamicOffset: true } },
            { binding: 5, visibility: GPUShaderStage.VERTEX, buffer: { type: 'read-only-storage' } },
            { binding: 6, visibility: GPUShaderStage.VERTEX, buffer: { type: 'read-only-storage' } },
            { binding: 7, visibility: GPUShaderStage.VERTEX | GPUShaderStage.FRAGMENT, buffer: { type: 'read-only-storage' } },
            { binding: 8, visibility: GPUShaderStage.VERTEX, buffer: { type: 'read-only-storage' } },
        ],
    });
    state.postGroup0Layout = state.gpuDevice.createBindGroupLayout({
        entries: [
            { binding: 0, visibility: GPUShaderStage.VERTEX | GPUShaderStage.FRAGMENT, buffer: { type: 'uniform', hasDynamicOffset: true } },
        ],
    });
    state.textureBindGroupLayout = state.gpuDevice.createBindGroupLayout({
        entries: [
            { binding: 0, visibility: GPUShaderStage.FRAGMENT, texture: { sampleType: 'float' } },
            { binding: 1, visibility: GPUShaderStage.FRAGMENT, sampler: { type: 'filtering' } },
            { binding: 2, visibility: GPUShaderStage.FRAGMENT, sampler: { type: 'non-filtering' } },
            { binding: 3, visibility: GPUShaderStage.FRAGMENT, sampler: { type: 'filtering' } },
            { binding: 4, visibility: GPUShaderStage.FRAGMENT, sampler: { type: 'non-filtering' } },
            { binding: 5, visibility: GPUShaderStage.FRAGMENT, sampler: { type: 'filtering' } },
            { binding: 6, visibility: GPUShaderStage.FRAGMENT, sampler: { type: 'non-filtering' } },
            { binding: 7, visibility: GPUShaderStage.FRAGMENT, texture: { sampleType: 'float' } },
            { binding: 8, visibility: GPUShaderStage.FRAGMENT, texture: { sampleType: 'float' } },
            { binding: 9, visibility: GPUShaderStage.FRAGMENT, texture: { sampleType: 'uint' } },
            { binding: 10, visibility: GPUShaderStage.FRAGMENT, texture: { sampleType: 'float' } },
        ],
    });
    state.materialBindGroupLayout = state.gpuDevice.createBindGroupLayout({
        entries: [
            { binding: 0, visibility: GPUShaderStage.FRAGMENT, texture: { sampleType: 'float' } },
            { binding: 1, visibility: GPUShaderStage.FRAGMENT, sampler: { type: 'filtering' } },
            { binding: 2, visibility: GPUShaderStage.FRAGMENT, texture: { sampleType: 'float' } },
            { binding: 3, visibility: GPUShaderStage.FRAGMENT, texture: { sampleType: 'float' } },
            { binding: 4, visibility: GPUShaderStage.FRAGMENT, texture: { sampleType: 'float' } },
            { binding: 5, visibility: GPUShaderStage.FRAGMENT, texture: { sampleType: 'float' } },
            { binding: 6, visibility: GPUShaderStage.FRAGMENT, texture: { sampleType: 'float' } },
            { binding: 7, visibility: GPUShaderStage.FRAGMENT, texture: { sampleType: 'float' } },
            { binding: 8, visibility: GPUShaderStage.FRAGMENT, texture: { sampleType: 'float' } },
            { binding: 9, visibility: GPUShaderStage.FRAGMENT, sampler: { type: 'filtering' } },
            { binding: 10, visibility: GPUShaderStage.FRAGMENT, sampler: { type: 'non-filtering' } },
            { binding: 11, visibility: GPUShaderStage.FRAGMENT, sampler: { type: 'non-filtering' } },
            { binding: 12, visibility: GPUShaderStage.FRAGMENT, sampler: { type: 'non-filtering' } },
        ],
    });
    state.lightingGroup2Layout = state.gpuDevice.createBindGroupLayout({
        entries: [
            { binding: 0, visibility: GPUShaderStage.FRAGMENT, texture: { sampleType: 'depth' } },
            { binding: 1, visibility: GPUShaderStage.FRAGMENT, sampler: { type: 'non-filtering' } },
            { binding: 2, visibility: GPUShaderStage.FRAGMENT, texture: { sampleType: 'float' } },
            { binding: 3, visibility: GPUShaderStage.FRAGMENT, sampler: { type: 'filtering' } },
            { binding: 4, visibility: GPUShaderStage.FRAGMENT, texture: { sampleType: 'unfilterable-float' } },
            { binding: 5, visibility: GPUShaderStage.FRAGMENT, texture: { sampleType: 'unfilterable-float' } },
            { binding: 6, visibility: GPUShaderStage.FRAGMENT, texture: { sampleType: 'unfilterable-float' } },
            { binding: 7, visibility: GPUShaderStage.FRAGMENT, texture: { sampleType: 'unfilterable-float' } },
            { binding: 8, visibility: GPUShaderStage.FRAGMENT, buffer: { type: 'read-only-storage' } },
            { binding: 9, visibility: GPUShaderStage.FRAGMENT, buffer: { type: 'read-only-storage' } },
            { binding: 10, visibility: GPUShaderStage.FRAGMENT, buffer: { type: 'read-only-storage' } },
            { binding: 11, visibility: GPUShaderStage.FRAGMENT, buffer: { type: 'read-only-storage' } },
            { binding: 12, visibility: GPUShaderStage.FRAGMENT, texture: { sampleType: 'depth' } },
            { binding: 13, visibility: GPUShaderStage.FRAGMENT, buffer: { type: 'read-only-storage' } },
            { binding: 14, visibility: GPUShaderStage.VERTEX | GPUShaderStage.FRAGMENT, buffer: { type: 'read-only-storage' } },
            { binding: 15, visibility: GPUShaderStage.FRAGMENT, texture: { sampleType: 'unfilterable-float' } },
        ],
    });
    state.fullscreenGroup0Layout = state.gpuDevice.createBindGroupLayout({
        entries: [
            { binding: 0, visibility: GPUShaderStage.VERTEX | GPUShaderStage.FRAGMENT, buffer: { type: 'uniform', hasDynamicOffset: true } },
            { binding: 1, visibility: GPUShaderStage.VERTEX | GPUShaderStage.FRAGMENT, buffer: { type: 'uniform', hasDynamicOffset: true } },
        ],
    });
    state.fullscreenGroup1Layout = state.gpuDevice.createBindGroupLayout({
        entries: [
            { binding: 0, visibility: GPUShaderStage.FRAGMENT, texture: { sampleType: 'unfilterable-float' } },
            { binding: 1, visibility: GPUShaderStage.FRAGMENT, texture: { sampleType: 'unfilterable-float' } },
            { binding: 2, visibility: GPUShaderStage.FRAGMENT, texture: { sampleType: 'unfilterable-float' } },
            { binding: 3, visibility: GPUShaderStage.FRAGMENT, texture: { sampleType: 'unfilterable-float' } },
            { binding: 4, visibility: GPUShaderStage.FRAGMENT, sampler: { type: 'non-filtering' } },
            { binding: 5, visibility: GPUShaderStage.FRAGMENT, sampler: { type: 'filtering' } },
            { binding: 6, visibility: GPUShaderStage.FRAGMENT, buffer: { type: 'read-only-storage' } },
        ],
    });
    state.mainPipelineLayout = state.gpuDevice.createPipelineLayout({
        bindGroupLayouts: [state.mainGroup0Layout, state.materialBindGroupLayout, state.lightingGroup2Layout],
    });
    state.postPipelineLayout = state.gpuDevice.createPipelineLayout({
        bindGroupLayouts: [state.postGroup0Layout, state.textureBindGroupLayout],
    });
    state.fullscreenPipelineLayout = state.gpuDevice.createPipelineLayout({
        bindGroupLayouts: [state.fullscreenGroup0Layout, state.fullscreenGroup1Layout],
    });

    state.defaultWhiteTexture = state.gpuDevice.createTexture({
        size: [1, 1],
        format: 'rgba8unorm',
        usage: GPUTextureUsage.TEXTURE_BINDING | GPUTextureUsage.COPY_DST,
    });
    state.gpuDevice.queue.writeTexture(
        { texture: state.defaultWhiteTexture },
        new Uint8Array([255, 255, 255, 255]),
        { bytesPerRow: 4, rowsPerImage: 1 },
        { width: 1, height: 1 }
    );
    state.defaultIntegerTexture = state.gpuDevice.createTexture({
        size: [1, 1],
        format: 'r8uint',
        usage: GPUTextureUsage.TEXTURE_BINDING,
    });
    state.defaultWhiteTextureBindGroup = state.gpuDevice.createBindGroup({
        layout: state.textureBindGroupLayout,
        entries: [
            { binding: 0, resource: state.defaultWhiteTexture.createView() },
            { binding: 1, resource: state.linearClampSampler },
            { binding: 2, resource: state.pointClampSampler },
            { binding: 3, resource: state.linearWrapSampler },
            { binding: 4, resource: state.pointWrapSampler },
            { binding: 5, resource: state.linearMirrorSampler },
            { binding: 6, resource: state.pointMirrorSampler },
            { binding: 7, resource: state.defaultWhiteTexture.createView() },
            { binding: 8, resource: state.defaultWhiteTexture.createView() },
            { binding: 9, resource: state.defaultIntegerTexture.createView() },
            { binding: 10, resource: state.defaultWhiteTexture.createView() },
        ],
    });

    state.defaultDepthTexture = state.gpuDevice.createTexture({
        size: [1, 1],
        format: 'depth32float',
        usage: GPUTextureUsage.TEXTURE_BINDING | GPUTextureUsage.RENDER_ATTACHMENT,
    });
    state.defaultDepthView = state.defaultDepthTexture.createView();

    state.defaultZeroRgba16fTexture = state.gpuDevice.createTexture({
        size: [1, 1],
        format: 'rgba16float',
        usage: GPUTextureUsage.TEXTURE_BINDING | GPUTextureUsage.RENDER_ATTACHMENT,
    });
    state.defaultZeroRgba16fView = state.defaultZeroRgba16fTexture.createView();

    const initEncoder = state.gpuDevice.createCommandEncoder();
    const clearDepthPass = initEncoder.beginRenderPass({
        colorAttachments: [{ view: state.defaultZeroRgba16fView, clearValue: { r: 0, g: 0, b: 0, a: 0 }, loadOp: 'clear', storeOp: 'store' }],
        depthStencilAttachment: { view: state.defaultDepthView, depthClearValue: 1.0, depthLoadOp: 'clear', depthStoreOp: 'store' },
    });
    clearDepthPass.end();
    state.gpuDevice.queue.submit([initEncoder.finish()]);

    state.defaultLightingCbBuffer = state.gpuDevice.createBuffer({
        size: 2048,
        usage: GPUBufferUsage.UNIFORM | GPUBufferUsage.COPY_DST,
    });
    state.defaultMorphBuffer = state.gpuDevice.createBuffer({
        size: 16,
        usage: GPUBufferUsage.STORAGE,
    });
    state.defaultObjectDataBuffer = state.gpuDevice.createBuffer({
        size: 480,
        usage: GPUBufferUsage.STORAGE,
    });
    state.defaultClusterStorageBuffer = state.gpuDevice.createBuffer({
        size: 256,
        usage: GPUBufferUsage.STORAGE,
    });

    state.cubeVertexBuf = state.gpuDevice.createBuffer({
        size: CUBE_VERTS.byteLength,
        usage: GPUBufferUsage.VERTEX | GPUBufferUsage.COPY_DST,
    });
    state.gpuDevice.queue.writeBuffer(state.cubeVertexBuf, 0, CUBE_VERTS);

    state.cubeIndexBuf = state.gpuDevice.createBuffer({
        size: CUBE_INDICES.byteLength,
        usage: GPUBufferUsage.INDEX | GPUBufferUsage.COPY_DST,
    });
    state.gpuDevice.queue.writeBuffer(state.cubeIndexBuf, 0, CUBE_INDICES);

    state.fallbackBindGroupLayout = state.gpuDevice.createBindGroupLayout({
        entries: [
            { binding: 0, visibility: GPUShaderStage.VERTEX | GPUShaderStage.FRAGMENT, buffer: { type: 'uniform' } },
            { binding: 1, visibility: GPUShaderStage.VERTEX, buffer: { type: 'read-only-storage' } },
        ],
    });

    return getAdapterName();
}

/**
 * Creates the default instanced-cube fallback pipeline from host-supplied WGSL (camera uniform at @group(0) @binding(0),
 * instance storage array at @group(0) @binding(1), vertex position/normal at locations 0/1).
 */
export function setFallbackShader(wgsl: string, vertexEntry: string, fragmentEntry: string) {
    if (!state.gpuDevice || !state.fallbackBindGroupLayout) throw new Error('setFallbackShader called before initWebGpu.');
    const shaderModule = state.gpuDevice.createShaderModule({ code: wgsl });
    state.fallbackPipeline = state.gpuDevice.createRenderPipeline({
        layout: state.gpuDevice.createPipelineLayout({ bindGroupLayouts: [state.fallbackBindGroupLayout] }),
        vertex: {
            module: shaderModule,
            entryPoint: vertexEntry,
            buffers: [{
                arrayStride: 24,
                attributes: [
                    { shaderLocation: 0, offset: 0, format: 'float32x3' },
                    { shaderLocation: 1, offset: 12, format: 'float32x3' },
                ],
            }],
        },
        fragment: {
            module: shaderModule,
            entryPoint: fragmentEntry,
            targets: [{ format: state.canvasFormat }],
        },
        primitive: { topology: 'triangle-list', cullMode: 'back' },
        depthStencil: { format: 'depth24plus', depthWriteEnabled: true, depthCompare: 'less' },
    });
}

export function resizeWebGpu(width: number, height: number) {
    if (!state.gpuDevice || width <= 0 || height <= 0) return;
    if (width === state.canvasWidth && height === state.canvasHeight) return;
    state.canvasWidth = width;
    state.canvasHeight = height;
    recreateFallbackDepthTexture();
}

function recreateFallbackDepthTexture() {
    if (!state.gpuDevice) return;
    if (state.fallbackDepthTexture) state.fallbackDepthTexture.destroy();
    state.fallbackDepthTexture = state.gpuDevice.createTexture({
        size: [state.canvasWidth, state.canvasHeight],
        format: 'depth24plus',
        usage: GPUTextureUsage.RENDER_ATTACHMENT,
    });
}

function rebuildFallbackBindGroupIfReady() {
    if (!state.fallbackPipeline || !state.gpuDevice || !state.fallbackBindGroupLayout) return;
    const camBuf = state.buffers.get(state.fallbackCameraBufHandle);
    const instBuf = state.buffers.get(state.fallbackInstanceBufHandle);
    if (!camBuf || !instBuf) return;
    state.fallbackBindGroup = state.gpuDevice.createBindGroup({
        layout: state.fallbackBindGroupLayout,
        entries: [
            { binding: 0, resource: { buffer: camBuf } },
            { binding: 1, resource: { buffer: instBuf } },
        ],
    });
}

export function getAdapterName() {
    const info = state.gpuAdapter?.info;
    if (info && (info.description || info.vendor || info.architecture)) {
        return [info.vendor, info.architecture, info.description].filter(Boolean).join(' ').trim();
    }
    return 'WebGPU Hardware Adapter';
}

export function getPreferredCanvasFormat() {
    return state.canvasFormat;
}

export function getSupportsTextureCompressionBc() {
    return state.supportsTextureCompressionBc;
}

export function configureSurface(_canvasId: string, width: number, height: number) {
    resizeWebGpu(width, height);
}

const bufferAlignment = 16;
const minimumBufferBytes = 256;
const writeAlignment = 4;

export function createBuffer(handle: number, sizeBytes: number, usageFlags: number) {
    if (!state.gpuDevice) return;
    const alignedSize = Math.max(minimumBufferBytes, Math.ceil(sizeBytes / bufferAlignment) * bufferAlignment);
    const limit = state.gpuDevice.limits.maxBufferSize;
    if (!Number.isSafeInteger(sizeBytes) || sizeBytes <= 0 || alignedSize > limit) {
        throw new RangeError(`Invalid GPU buffer size ${sizeBytes} (aligned ${alignedSize}, device limit ${limit})`);
    }
    let gpuUsage = GPUBufferUsage.COPY_DST | GPUBufferUsage.COPY_SRC;
    if ((usageFlags & 1) !== 0) gpuUsage |= GPUBufferUsage.VERTEX;
    if ((usageFlags & 2) !== 0) gpuUsage |= GPUBufferUsage.INDEX;
    if ((usageFlags & 4) !== 0) gpuUsage |= GPUBufferUsage.UNIFORM;
    if ((usageFlags & 8) !== 0 || (usageFlags & 16) !== 0) gpuUsage |= GPUBufferUsage.STORAGE;
    if ((usageFlags & 32) !== 0) gpuUsage |= GPUBufferUsage.INDIRECT;

    const buf = state.gpuDevice.createBuffer({ size: alignedSize, usage: gpuUsage });
    state.buffers.set(handle, buf);
    state.bufferSizes.set(handle, alignedSize);

    if (handle === 1) {
        state.rootConstantRingHandle = handle;
        state.postGroup0BindGroup = null;
        state.mainGroup0BindGroups.clear();
    } else if ((usageFlags & 4) !== 0 && state.fallbackCameraBufHandle === 2) {
        state.fallbackCameraBufHandle = handle;
        rebuildFallbackBindGroupIfReady();
    } else if ((usageFlags & 8) !== 0 && state.fallbackInstanceBufHandle === 3) {
        state.fallbackInstanceBufHandle = handle;
        rebuildFallbackBindGroupIfReady();
    }
}

export function destroyBuffer(handle: number) {
    const buf = state.buffers.get(handle);
    if (buf) { buf.destroy(); state.buffers.delete(handle); }
    state.bufferSizes.delete(handle);
    state.mainGroup0BindGroups.clear();
    state.lightingGroup2BindGroups.clear();
    state.fullscreenGroup0BindGroups.clear();
    if (handle === state.rootConstantRingHandle) state.postGroup0BindGroup = null;
}

export function copyMemoryViewToScratch(memView: MemoryView, isStream: boolean) {
    const len = memView.byteLength;
    if (!Number.isSafeInteger(len) || len < 0) {
        throw new RangeError(`Invalid upload byte length ${len}`);
    }
    let buf = isStream ? state.streamScratch : state.uploadScratch;
    if (buf.byteLength < len) {
        const next = Math.max(len, Math.min(buf.byteLength * 2, state.gpuDevice?.limits.maxBufferSize ?? len));
        buf = new Uint8Array(next);
        if (isStream) state.streamScratch = buf;
        else state.uploadScratch = buf;
    }
    const target = buf.subarray(0, len);
    memView.copyTo(target);
    return target;
}

export function writeBuffer(handle: number, dataView: MemoryView, dstOffset: number) {
    const buf = state.buffers.get(handle);
    if (!buf || !state.gpuDevice || dataView.byteLength === 0) return;
    const size = state.bufferSizes.get(handle);
    if (size === undefined || !Number.isSafeInteger(dstOffset) || dstOffset < 0 ||
        dstOffset % writeAlignment !== 0 || dataView.byteLength % writeAlignment !== 0 ||
        dstOffset > size - dataView.byteLength) {
        throw new RangeError(`Invalid GPU buffer write: offset ${dstOffset}, bytes ${dataView.byteLength}, capacity ${size}`);
    }
    const bytes = copyMemoryViewToScratch(dataView, false);
    state.gpuDevice.queue.writeBuffer(buf, dstOffset, bytes.buffer, bytes.byteOffset, bytes.byteLength);
}

export function createTexture(handle: number, width: number, height: number, formatId: number, usageFlags: number, mipLevels: number = 1) {
    if (!state.gpuDevice) return;
    if (handle === 1) {
        state.swapChainTextureHandle = handle;
        return;
    }
    const fmt = FORMAT_MAP[formatId] || state.canvasFormat;
    let gpuUsage = GPUTextureUsage.COPY_DST | GPUTextureUsage.COPY_SRC;
    if ((usageFlags & 1) !== 0) gpuUsage |= GPUTextureUsage.TEXTURE_BINDING;
    if ((usageFlags & 2) !== 0 || (usageFlags & 4) !== 0) gpuUsage |= GPUTextureUsage.RENDER_ATTACHMENT;
    if ((usageFlags & 8) !== 0) gpuUsage |= GPUTextureUsage.STORAGE_BINDING;

    const w = Math.max(1, width);
    const h = Math.max(1, height);
    const tex = state.gpuDevice.createTexture({
        size: [w, h],
        mipLevelCount: Math.max(1, mipLevels),
        format: fmt,
        usage: gpuUsage,
    });
    state.textures.set(handle, tex);
    state.textureViews.set(handle, tex.createView());
    state.textureFormats.set(handle, fmt);
    state.textureSizes.set(handle, { width: w, height: h });
    for (const key of state.textureBindGroups.keys()) {
        const [primary, secondary] = key.split(',').map(Number);
        if (primary === handle || secondary === handle) state.textureBindGroups.delete(key);
    }
    state.materialBindGroups.clear();
}

export function destroyTexture(handle: number) {
    const tex = state.textures.get(handle);
    if (tex) {
        // A transient layer may be released after encoding but before Queue.submit.
        // Remove its handle now; WebGPU only retains previously submitted uses.
        if (state.pendingEncoders.length) state.pendingTextureDestruction.push(tex);
        else tex.destroy();
        state.textures.delete(handle);
    }
    state.textureViews.delete(handle);
    state.textureFormats.delete(handle);
    state.textureSizes.delete(handle);
    for (const key of state.textureBindGroups.keys()) {
        const [primary, secondary] = key.split(',').map(Number);
        if (primary === handle || secondary === handle) state.textureBindGroups.delete(key);
    }

    state.materialBindGroups.clear();
    state.lightingGroup2BindGroups.clear();
    state.fullscreenGroup1BindGroups.clear();
}

export async function readTexturePixel(handle: number, x: number, y: number): Promise<string> {
    if (!state.gpuDevice) throw new Error('WebGPU device is unavailable.');
    const texture = state.textures.get(handle);
    const size = state.textureSizes.get(handle);
    if (!texture || !size || x >= size.width || y >= size.height) {
        throw new Error(`Texture pixel ${handle}:${x},${y} is outside the available texture.`);
    }
    const readback = state.gpuDevice.createBuffer({
        size: 256,
        usage: GPUBufferUsage.COPY_DST | GPUBufferUsage.MAP_READ,
    });
    const encoder = state.gpuDevice.createCommandEncoder();
    encoder.copyTextureToBuffer(
        { texture, origin: { x, y, z: 0 } },
        { buffer: readback, bytesPerRow: 256 },
        { width: 1, height: 1, depthOrArrayLayers: 1 },
    );
    state.gpuDevice.queue.submit([encoder.finish()]);
    await readback.mapAsync(GPUMapMode.READ);
    const value = new DataView(readback.getMappedRange()).getUint32(0, true);
    readback.unmap();
    readback.destroy();
    return String(value);
}

function getBytesPerPixel(fmt: GPUTextureFormat) {
    switch (fmt) {
        case 'r8unorm':
        case 'r8uint':
            return 1;
        case 'r16uint':
        case 'depth16unorm':
            return 2;
        case 'rgba16float':
            return 8;
        case 'rgba32float':
            return 16;
        default:
            return 4;
    }
}

function getTextureDataLayout(fmt: GPUTextureFormat, width: number, height: number) {
    const blockBytes = fmt === 'bc4-r-unorm' ? 8 :
        fmt === 'bc5-rg-unorm' || fmt.startsWith('bc7-') ||
        fmt.startsWith('etc2-') || fmt.startsWith('astc-') ? 16 : 0;
    if (blockBytes > 0) {
        return {
            bytesPerRow: Math.ceil(width / 4) * blockBytes,
            rowsPerImage: Math.ceil(height / 4),
        };
    }

    return { bytesPerRow: width * getBytesPerPixel(fmt), rowsPerImage: height };
}

function isBlockCompressedFormat(fmt: GPUTextureFormat) {
    return fmt.startsWith('bc') || fmt.startsWith('etc2-') || fmt.startsWith('astc-');
}

export function writeTexture2D(handle: number, rgbaView: MemoryView, width: number, height: number) {
    writeTextureMip(handle, rgbaView, width, height, 0);
}

export function writeTextureRegion2D(
    handle: number,
    rgbaView: MemoryView,
    x: number,
    y: number,
    width: number,
    height: number,
    sourceRowStrideBytes: number
) {
    const tex = state.textures.get(handle);
    if (!tex || !state.gpuDevice || rgbaView.byteLength === 0 || width <= 0 || height <= 0) return;
    const bytes = copyMemoryViewToScratch(rgbaView, false);
    const fmt = state.textureFormats.get(handle) || 'rgba8unorm';
    if (isBlockCompressedFormat(fmt)) throw new Error('WebGPU compressed textures do not support partial-region uploads.');
    const bpp = getBytesPerPixel(fmt);
    const srcStride = sourceRowStrideBytes > 0 ? sourceRowStrideBytes : width * bpp;
    state.gpuDevice.queue.writeTexture(
        { texture: tex, mipLevel: 0, origin: { x, y, z: 0 } },
        bytes,
        { bytesPerRow: srcStride },
        { width, height, depthOrArrayLayers: 1 }
    );
}

export function writeTextureMip(handle: number, rgbaView: MemoryView, width: number, height: number, mipLevel: number) {
    const tex = state.textures.get(handle);
    if (!tex || !state.gpuDevice || rgbaView.byteLength === 0) return;
    const bytes = copyMemoryViewToScratch(rgbaView, false);
    const fmt = state.textureFormats.get(handle) || 'rgba8unorm';
    const layout = getTextureDataLayout(fmt, width, height);
    state.gpuDevice.queue.writeTexture(
        { texture: tex, mipLevel },
        bytes,
        layout,
        { width, height }
    );
}

