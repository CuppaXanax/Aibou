// Real WebGPU backend bridge for Aibou.Rhi.WebGpu (BrowserWebGpuBridge [JSImport] target)

let gpuAdapter = null;
let gpuDevice = null;
let gpuContext = null;
let canvasFormat = 'bgra8unorm';
let fallbackDepthTexture = null;
let canvasWidth = 1280;
let canvasHeight = 720;

const buffers = new Map();
const bufferSizes = new Map();
const textures = new Map();
const textureViews = new Map();
const textureFormats = new Map();
const textureBindGroups = new Map();
// Material bind groups keyed by base color, normal, metal-rough and emissive texture handles.
const materialBindGroups = new Map();
const mainGroup0BindGroups = new Map();
const lightingGroup2BindGroups = new Map();
const fullscreenGroup0BindGroups = new Map();
const fullscreenGroup1BindGroups = new Map();
const pipelines = new Map();
const pipelineKinds = new Map();
const computePipelines = new Map();

let linearSampler = null;
let pointClampSampler = null;
let linearClampSampler = null;
let linearWrapSampler = null;
let pointWrapSampler = null;
let mainGroup0Layout = null;
let postGroup0Layout = null;
let textureBindGroupLayout = null;
let materialBindGroupLayout = null;
let lightingGroup2Layout = null;
let fullscreenGroup0Layout = null;
let fullscreenGroup1Layout = null;
let mainPipelineLayout = null;
let postPipelineLayout = null;
let fullscreenPipelineLayout = null;
let postGroup0BindGroup = null;
let defaultWhiteTexture = null;
let defaultWhiteTextureBindGroup = null;
let defaultWhiteView = null;
let defaultDepthTexture = null;
let defaultDepthView = null;
let defaultZeroRgba16fTexture = null;
let defaultZeroRgba16fView = null;
let defaultLightingCbBuffer = null;
let swapChainTextureHandle = 1;
let rootConstantRingHandle = 1;

// Reusable scratch buffers to avoid per-call dataView.slice() allocations on JSInterop boundaries
let uploadScratch = new Uint8Array(65536);
let streamScratch = new Uint8Array(65536);

// Default instanced-cube fallback pipeline used when a sample submits raw draws without an explicit SetPipeline
let fallbackCameraBufHandle = 2;
let fallbackInstanceBufHandle = 3;
let cubeVertexBuf = null;
let cubeIndexBuf = null;
let fallbackPipeline = null;
let fallbackBindGroup = null;
let fallbackBindGroupLayout = null;

let pendingEncoders = [];

const FORMAT_MAP = {
    0: null,
    1: 'rgba8unorm',
    2: 'rgba8unorm-srgb',
    3: 'bgra8unorm',
    4: 'rgba16float',
    5: 'rg16float',
    6: 'rgba32float',
    7: 'r32float',
    8: 'depth32float',
    9: 'depth24plus-stencil8',
    10: 'r16uint',
    11: 'r32uint',
};

const COMPARE_MAP = ['never', 'less', 'equal', 'less-equal', 'greater', 'not-equal', 'greater-equal', 'always'];
const STENCIL_OP_MAP = ['keep', 'zero', 'replace', 'increment-clamp', 'decrement-clamp', 'invert', 'increment-wrap', 'decrement-wrap'];
const CULL_MAP = ['none', 'front', 'back'];

const FALLBACK_WGSL = /* wgsl */`
struct CameraUniform {
    viewProj : mat4x4<f32>,
    camPosTime : vec4<f32>,
};

struct InstanceData {
    model : mat4x4<f32>,
    color : vec4<f32>,
};

@group(0) @binding(0) var<uniform> cam : CameraUniform;
@group(0) @binding(1) var<storage, read> instances : array<InstanceData>;

struct VSIn {
    @location(0) pos : vec3<f32>,
    @location(1) normal : vec3<f32>,
};

struct VSOut {
    @builtin(position) clipPos : vec4<f32>,
    @location(0) worldPos : vec3<f32>,
    @location(1) worldNormal : vec3<f32>,
    @location(2) color : vec3<f32>,
};

@vertex
fn vs_main(input : VSIn, @builtin(instance_index) iid : u32) -> VSOut {
    let inst = instances[iid];
    let wp = inst.model * vec4<f32>(input.pos, 1.0);
    let wn = normalize((inst.model * vec4<f32>(input.normal, 0.0)).xyz);

    var out : VSOut;
    out.clipPos = cam.viewProj * wp;
    out.worldPos = wp.xyz;
    out.worldNormal = wn;
    out.color = inst.color.rgb;
    return out;
}

@fragment
fn fs_main(input : VSOut) -> @location(0) vec4<f32> {
    let N = normalize(input.worldNormal);
    let V = normalize(cam.camPosTime.xyz - input.worldPos);
    let L1 = normalize(vec3<f32>(0.6, 0.85, 0.45));
    let L2 = normalize(vec3<f32>(-0.7, 0.35, -0.5));

    let ndl1 = max(dot(N, L1), 0.0);
    let ndl2 = max(dot(N, L2), 0.0);

    let H1 = normalize(L1 + V);
    let spec = pow(max(dot(N, H1), 0.0), 48.0) * 0.55;
    let fresnel = pow(1.0 - max(dot(N, V), 0.0), 3.0) * 0.28;

    let hemi = mix(vec3<f32>(0.08, 0.10, 0.16), vec3<f32>(0.26, 0.34, 0.48), N.y * 0.5 + 0.5);
    let lit = input.color * (hemi + vec3<f32>(1.15, 1.08, 0.98) * ndl1 + vec3<f32>(0.35, 0.50, 0.85) * ndl2)
            + vec3<f32>(spec + fresnel * 0.7, spec + fresnel * 0.85, spec + fresnel);

    let dist = length(cam.camPosTime.xyz - input.worldPos);
    let fog = clamp((dist - 28.0) / 55.0, 0.0, 0.75);
    let bg = vec3<f32>(0.05, 0.07, 0.12);
    return vec4<f32>(mix(lit, bg, fog), 1.0);
}
`;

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

export async function initWebGpu(canvas) {
    if (!navigator.gpu) {
        throw new Error('WebGPU is not supported in this browser. Try Chrome, Edge, or Chromium 113+.');
    }
    gpuAdapter = await navigator.gpu.requestAdapter({ powerPreference: 'high-performance' });
    if (!gpuAdapter) throw new Error('No WebGPU adapter found.');

    gpuDevice = await gpuAdapter.requestDevice();
    gpuContext = canvas.getContext('webgpu');
    canvasFormat = navigator.gpu.getPreferredCanvasFormat();
    canvasWidth = canvas.width;
    canvasHeight = canvas.height;

    gpuContext.configure({ device: gpuDevice, format: canvasFormat, alphaMode: 'opaque' });
    recreateFallbackDepthTexture();

    linearSampler = gpuDevice.createSampler({ magFilter: 'linear', minFilter: 'linear' });
    pointClampSampler = gpuDevice.createSampler({
        magFilter: 'nearest',
        minFilter: 'nearest',
        addressModeU: 'clamp-to-edge',
        addressModeV: 'clamp-to-edge',
    });
    linearClampSampler = gpuDevice.createSampler({
        magFilter: 'linear',
        minFilter: 'linear',
        addressModeU: 'clamp-to-edge',
        addressModeV: 'clamp-to-edge',
    });
    linearWrapSampler = gpuDevice.createSampler({
        magFilter: 'linear',
        minFilter: 'linear',
        addressModeU: 'repeat',
        addressModeV: 'repeat',
    });
    pointWrapSampler = gpuDevice.createSampler({
        magFilter: 'nearest',
        minFilter: 'nearest',
        addressModeU: 'repeat',
        addressModeV: 'repeat',
    });

    mainGroup0Layout = gpuDevice.createBindGroupLayout({
        entries: [
            { binding: 0, visibility: GPUShaderStage.VERTEX | GPUShaderStage.FRAGMENT, buffer: { type: 'uniform', hasDynamicOffset: true } },
            { binding: 1, visibility: GPUShaderStage.VERTEX | GPUShaderStage.FRAGMENT, buffer: { type: 'uniform', hasDynamicOffset: true } },
            { binding: 2, visibility: GPUShaderStage.VERTEX, buffer: { type: 'read-only-storage', hasDynamicOffset: true } },
            { binding: 3, visibility: GPUShaderStage.VERTEX, buffer: { type: 'read-only-storage', hasDynamicOffset: true } },
            { binding: 4, visibility: GPUShaderStage.VERTEX | GPUShaderStage.FRAGMENT, buffer: { type: 'uniform', hasDynamicOffset: true } },
        ],
    });
    postGroup0Layout = gpuDevice.createBindGroupLayout({
        entries: [
            { binding: 0, visibility: GPUShaderStage.VERTEX | GPUShaderStage.FRAGMENT, buffer: { type: 'uniform', hasDynamicOffset: true } },
        ],
    });
    textureBindGroupLayout = gpuDevice.createBindGroupLayout({
        entries: [
            { binding: 0, visibility: GPUShaderStage.FRAGMENT, texture: { sampleType: 'float' } },
            { binding: 1, visibility: GPUShaderStage.FRAGMENT, sampler: { type: 'filtering' } },
            { binding: 2, visibility: GPUShaderStage.FRAGMENT, sampler: { type: 'non-filtering' } },
            { binding: 3, visibility: GPUShaderStage.FRAGMENT, sampler: { type: 'filtering' } },
            { binding: 4, visibility: GPUShaderStage.FRAGMENT, sampler: { type: 'non-filtering' } },
        ],
    });
    materialBindGroupLayout = gpuDevice.createBindGroupLayout({
        entries: [
            { binding: 0, visibility: GPUShaderStage.FRAGMENT, texture: { sampleType: 'float' } },
            { binding: 1, visibility: GPUShaderStage.FRAGMENT, sampler: { type: 'filtering' } },
            { binding: 2, visibility: GPUShaderStage.FRAGMENT, texture: { sampleType: 'float' } },
            { binding: 3, visibility: GPUShaderStage.FRAGMENT, texture: { sampleType: 'float' } },
            { binding: 4, visibility: GPUShaderStage.FRAGMENT, texture: { sampleType: 'float' } },
        ],
    });
    lightingGroup2Layout = gpuDevice.createBindGroupLayout({
        entries: [
            { binding: 0, visibility: GPUShaderStage.FRAGMENT, texture: { sampleType: 'depth' } },
            { binding: 1, visibility: GPUShaderStage.FRAGMENT, sampler: { type: 'non-filtering' } },
            { binding: 2, visibility: GPUShaderStage.FRAGMENT, texture: { sampleType: 'float' } },
            { binding: 3, visibility: GPUShaderStage.FRAGMENT, sampler: { type: 'filtering' } },
            { binding: 4, visibility: GPUShaderStage.FRAGMENT, texture: { sampleType: 'unfilterable-float' } },
        ],
    });
    fullscreenGroup0Layout = gpuDevice.createBindGroupLayout({
        entries: [
            { binding: 0, visibility: GPUShaderStage.VERTEX | GPUShaderStage.FRAGMENT, buffer: { type: 'uniform', hasDynamicOffset: true } },
            { binding: 1, visibility: GPUShaderStage.VERTEX | GPUShaderStage.FRAGMENT, buffer: { type: 'uniform', hasDynamicOffset: true } },
        ],
    });
    fullscreenGroup1Layout = gpuDevice.createBindGroupLayout({
        entries: [
            { binding: 0, visibility: GPUShaderStage.FRAGMENT, texture: { sampleType: 'unfilterable-float' } },
            { binding: 1, visibility: GPUShaderStage.FRAGMENT, texture: { sampleType: 'unfilterable-float' } },
            { binding: 2, visibility: GPUShaderStage.FRAGMENT, texture: { sampleType: 'unfilterable-float' } },
            { binding: 3, visibility: GPUShaderStage.FRAGMENT, texture: { sampleType: 'unfilterable-float' } },
            { binding: 4, visibility: GPUShaderStage.FRAGMENT, sampler: { type: 'non-filtering' } },
            { binding: 5, visibility: GPUShaderStage.FRAGMENT, sampler: { type: 'filtering' } },
        ],
    });
    mainPipelineLayout = gpuDevice.createPipelineLayout({
        bindGroupLayouts: [mainGroup0Layout, materialBindGroupLayout, lightingGroup2Layout],
    });
    postPipelineLayout = gpuDevice.createPipelineLayout({
        bindGroupLayouts: [postGroup0Layout, textureBindGroupLayout],
    });
    fullscreenPipelineLayout = gpuDevice.createPipelineLayout({
        bindGroupLayouts: [fullscreenGroup0Layout, fullscreenGroup1Layout],
    });

    defaultWhiteTexture = gpuDevice.createTexture({
        size: [1, 1],
        format: 'rgba8unorm',
        usage: GPUTextureUsage.TEXTURE_BINDING | GPUTextureUsage.COPY_DST,
    });
    gpuDevice.queue.writeTexture(
        { texture: defaultWhiteTexture },
        new Uint8Array([255, 255, 255, 255]),
        { bytesPerRow: 4, rowsPerImage: 1 },
        { width: 1, height: 1 }
    );
    defaultWhiteTextureBindGroup = gpuDevice.createBindGroup({
        layout: textureBindGroupLayout,
        entries: [
            { binding: 0, resource: defaultWhiteTexture.createView() },
            { binding: 1, resource: linearClampSampler },
            { binding: 2, resource: pointClampSampler },
            { binding: 3, resource: linearWrapSampler },
            { binding: 4, resource: pointWrapSampler },
        ],
    });

    defaultDepthTexture = gpuDevice.createTexture({
        size: [1, 1],
        format: 'depth32float',
        usage: GPUTextureUsage.TEXTURE_BINDING | GPUTextureUsage.RENDER_ATTACHMENT,
    });
    defaultDepthView = defaultDepthTexture.createView();

    defaultZeroRgba16fTexture = gpuDevice.createTexture({
        size: [1, 1],
        format: 'rgba16float',
        usage: GPUTextureUsage.TEXTURE_BINDING | GPUTextureUsage.RENDER_ATTACHMENT,
    });
    defaultZeroRgba16fView = defaultZeroRgba16fTexture.createView();

    const initEncoder = gpuDevice.createCommandEncoder();
    const clearDepthPass = initEncoder.beginRenderPass({
        colorAttachments: [{ view: defaultZeroRgba16fView, clearValue: { r: 0, g: 0, b: 0, a: 0 }, loadOp: 'clear', storeOp: 'store' }],
        depthStencilAttachment: { view: defaultDepthView, depthClearValue: 1.0, depthLoadOp: 'clear', depthStoreOp: 'store' },
    });
    clearDepthPass.end();
    gpuDevice.queue.submit([initEncoder.finish()]);

    defaultLightingCbBuffer = gpuDevice.createBuffer({
        size: 768,
        usage: GPUBufferUsage.UNIFORM | GPUBufferUsage.COPY_DST,
    });

    cubeVertexBuf = gpuDevice.createBuffer({
        size: CUBE_VERTS.byteLength,
        usage: GPUBufferUsage.VERTEX | GPUBufferUsage.COPY_DST,
    });
    gpuDevice.queue.writeBuffer(cubeVertexBuf, 0, CUBE_VERTS);

    cubeIndexBuf = gpuDevice.createBuffer({
        size: CUBE_INDICES.byteLength,
        usage: GPUBufferUsage.INDEX | GPUBufferUsage.COPY_DST,
    });
    gpuDevice.queue.writeBuffer(cubeIndexBuf, 0, CUBE_INDICES);

    const shaderModule = gpuDevice.createShaderModule({ code: FALLBACK_WGSL });
    fallbackBindGroupLayout = gpuDevice.createBindGroupLayout({
        entries: [
            { binding: 0, visibility: GPUShaderStage.VERTEX | GPUShaderStage.FRAGMENT, buffer: { type: 'uniform' } },
            { binding: 1, visibility: GPUShaderStage.VERTEX, buffer: { type: 'read-only-storage' } },
        ],
    });

    fallbackPipeline = gpuDevice.createRenderPipeline({
        layout: gpuDevice.createPipelineLayout({ bindGroupLayouts: [fallbackBindGroupLayout] }),
        vertex: {
            module: shaderModule,
            entryPoint: 'vs_main',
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
            entryPoint: 'fs_main',
            targets: [{ format: canvasFormat }],
        },
        primitive: { topology: 'triangle-list', cullMode: 'back' },
        depthStencil: { format: 'depth24plus', depthWriteEnabled: true, depthCompare: 'less' },
    });

    return getAdapterName();
}

export function resizeWebGpu(width, height) {
    if (!gpuDevice || width <= 0 || height <= 0) return;
    if (width === canvasWidth && height === canvasHeight) return;
    canvasWidth = width;
    canvasHeight = height;
    recreateFallbackDepthTexture();
}

function recreateFallbackDepthTexture() {
    if (fallbackDepthTexture) fallbackDepthTexture.destroy();
    fallbackDepthTexture = gpuDevice.createTexture({
        size: [canvasWidth, canvasHeight],
        format: 'depth24plus',
        usage: GPUTextureUsage.RENDER_ATTACHMENT,
    });
}

function rebuildFallbackBindGroupIfReady() {
    const camBuf = buffers.get(fallbackCameraBufHandle);
    const instBuf = buffers.get(fallbackInstanceBufHandle);
    if (!camBuf || !instBuf || !gpuDevice || !fallbackBindGroupLayout) return;
    fallbackBindGroup = gpuDevice.createBindGroup({
        layout: fallbackBindGroupLayout,
        entries: [
            { binding: 0, resource: { buffer: camBuf } },
            { binding: 1, resource: { buffer: instBuf } },
        ],
    });
}

export function getAdapterName() {
    const info = gpuAdapter?.info;
    if (info && (info.description || info.vendor || info.architecture)) {
        return [info.vendor, info.architecture, info.description].filter(Boolean).join(' ').trim();
    }
    return 'WebGPU Hardware Adapter';
}

export function getPreferredCanvasFormat() {
    return canvasFormat;
}

export function configureSurface(canvasId, width, height) {
    resizeWebGpu(width, height);
}

export function createBuffer(handle, sizeBytes, usageFlags) {
    if (!gpuDevice) return;
    let gpuUsage = GPUBufferUsage.COPY_DST | GPUBufferUsage.COPY_SRC;
    if ((usageFlags & 1) !== 0) gpuUsage |= GPUBufferUsage.VERTEX;
    if ((usageFlags & 2) !== 0) gpuUsage |= GPUBufferUsage.INDEX;
    if ((usageFlags & 4) !== 0) gpuUsage |= GPUBufferUsage.UNIFORM;
    if ((usageFlags & 8) !== 0 || (usageFlags & 16) !== 0) gpuUsage |= GPUBufferUsage.STORAGE;
    if ((usageFlags & 32) !== 0) gpuUsage |= GPUBufferUsage.INDIRECT;

    const alignedSize = Math.max(256, (sizeBytes + 15) & ~15);
    const buf = gpuDevice.createBuffer({ size: alignedSize, usage: gpuUsage });
    buffers.set(handle, buf);
    bufferSizes.set(handle, alignedSize);

    if (handle === 1) {
        rootConstantRingHandle = handle;
        postGroup0BindGroup = null;
        mainGroup0BindGroups.clear();
    } else if ((usageFlags & 4) !== 0 && fallbackCameraBufHandle === 2) {
        fallbackCameraBufHandle = handle;
        rebuildFallbackBindGroupIfReady();
    } else if ((usageFlags & 8) !== 0 && fallbackInstanceBufHandle === 3) {
        fallbackInstanceBufHandle = handle;
        rebuildFallbackBindGroupIfReady();
    }
}

export function destroyBuffer(handle) {
    const buf = buffers.get(handle);
    if (buf) { buf.destroy(); buffers.delete(handle); }
    bufferSizes.delete(handle);
    mainGroup0BindGroups.clear();
    fullscreenGroup0BindGroups.clear();
    if (handle === rootConstantRingHandle) postGroup0BindGroup = null;
}

function copyMemoryViewToScratch(memView, isStream) {
    const len = memView.byteLength;
    let buf = isStream ? streamScratch : uploadScratch;
    if (buf.byteLength < len) {
        let next = buf.byteLength;
        while (next < len) next *= 2;
        buf = new Uint8Array(next);
        if (isStream) streamScratch = buf;
        else uploadScratch = buf;
    }
    const target = buf.subarray(0, len);
    memView.copyTo(target);
    return target;
}

export function writeBuffer(handle, dataView, dstOffset) {
    const buf = buffers.get(handle);
    if (!buf || !gpuDevice || dataView.byteLength === 0) return;
    const bytes = copyMemoryViewToScratch(dataView, false);
    gpuDevice.queue.writeBuffer(buf, dstOffset, bytes.buffer, bytes.byteOffset, bytes.byteLength);
}

export function createTexture(handle, width, height, formatId, usageFlags) {
    if (!gpuDevice) return;
    if (handle === 1) {
        swapChainTextureHandle = handle;
        return;
    }
    const fmt = FORMAT_MAP[formatId] || canvasFormat;
    let gpuUsage = GPUTextureUsage.COPY_DST | GPUTextureUsage.COPY_SRC;
    if ((usageFlags & 1) !== 0) gpuUsage |= GPUTextureUsage.TEXTURE_BINDING;
    if ((usageFlags & 2) !== 0 || (usageFlags & 4) !== 0) gpuUsage |= GPUTextureUsage.RENDER_ATTACHMENT;
    if ((usageFlags & 8) !== 0) gpuUsage |= GPUTextureUsage.STORAGE_BINDING;

    const tex = gpuDevice.createTexture({
        size: [Math.max(1, width), Math.max(1, height)],
        format: fmt,
        usage: gpuUsage,
    });
    textures.set(handle, tex);
    textureViews.set(handle, tex.createView());
    textureFormats.set(handle, fmt);
    textureBindGroups.delete(handle);
    materialBindGroups.clear();
}

export function destroyTexture(handle) {
    const tex = textures.get(handle);
    if (tex) { tex.destroy(); textures.delete(handle); }
    textureViews.delete(handle);
    textureFormats.delete(handle);
    textureBindGroups.delete(handle);
    materialBindGroups.clear();
    lightingGroup2BindGroups.clear();
    fullscreenGroup1BindGroups.clear();
}

export function writeTexture2D(handle, rgbaView, width, height) {
    const tex = textures.get(handle);
    if (!tex || !gpuDevice || rgbaView.byteLength === 0) return;
    const bytes = copyMemoryViewToScratch(rgbaView, false);
    gpuDevice.queue.writeTexture(
        { texture: tex },
        bytes,
        { bytesPerRow: width * 4, rowsPerImage: height },
        { width, height }
    );
}

function getVertexBuffersLayout(layoutId) {
    if (layoutId === 1) {
        return [{
            arrayStride: 48,
            attributes: [
                { shaderLocation: 0, offset: 0, format: 'float32x3' },
                { shaderLocation: 1, offset: 12, format: 'float32x3' },
                { shaderLocation: 2, offset: 24, format: 'float32x2' },
                { shaderLocation: 3, offset: 32, format: 'float32x4' },
            ],
        }];
    }
    if (layoutId === 2) {
        return [{
            arrayStride: 80,
            attributes: [
                { shaderLocation: 0, offset: 0, format: 'float32x3' },
                { shaderLocation: 1, offset: 12, format: 'float32x3' },
                { shaderLocation: 2, offset: 24, format: 'float32x2' },
                { shaderLocation: 3, offset: 32, format: 'float32x4' },
                { shaderLocation: 4, offset: 48, format: 'uint32x4' },
                { shaderLocation: 5, offset: 64, format: 'float32x4' },
            ],
        }];
    }
    if (layoutId === 3) {
        return [{
            arrayStride: 32,
            attributes: [
                { shaderLocation: 0, offset: 0, format: 'float32x2' },
                { shaderLocation: 1, offset: 8, format: 'float32x2' },
                { shaderLocation: 2, offset: 16, format: 'float32x4' },
            ],
        }];
    }
    return [];
}

export function createGraphicsPipeline(
    handle, wgslCode, vsEntry, fsEntry, vertexLayout,
    colorFormat0, colorFormat1, colorFormat2, colorFormat3,
    depthFormat, cullMode, blendMode, depthMode, stencilFlags, stencilMasks, colorWriteEnabled, bindingModel) {
    if (!gpuDevice || !wgslCode) return;

    const module = gpuDevice.createShaderModule({ code: wgslCode });
    const targets = [];
    const writeMask = colorWriteEnabled ? GPUColorWrite.ALL : 0;
    const blend = blendMode === 1
        ? { color: { srcFactor: 'src-alpha', dstFactor: 'one-minus-src-alpha', operation: 'add' }, alpha: { srcFactor: 'one', dstFactor: 'one-minus-src-alpha', operation: 'add' } }
        : blendMode === 2
            ? { color: { srcFactor: 'one', dstFactor: 'one', operation: 'add' }, alpha: { srcFactor: 'one', dstFactor: 'one', operation: 'add' } }
            : blendMode === 3
                ? { color: { srcFactor: 'one', dstFactor: 'one-minus-src-alpha', operation: 'add' }, alpha: { srcFactor: 'one', dstFactor: 'one-minus-src-alpha', operation: 'add' } }
                : undefined;

    for (const fmtId of [colorFormat0, colorFormat1, colorFormat2, colorFormat3]) {
        const fmt = FORMAT_MAP[fmtId];
        if (fmt) targets.push({ format: fmt, writeMask, blend });
    }

    const depthFmt = FORMAT_MAP[depthFormat];
    let depthStencil = undefined;
    if (depthFmt) {
        const depthWriteEnabled = depthMode === 1 || depthMode === 3;
        const depthCompare = depthMode === 0 ? 'always' : depthMode === 3 ? 'always' : 'less-equal';
        depthStencil = { format: depthFmt, depthWriteEnabled, depthCompare };
        if ((stencilFlags & 1) !== 0) {
            const cmp = COMPARE_MAP[(stencilFlags >>> 1) & 0xF] || 'always';
            const passOp = STENCIL_OP_MAP[(stencilFlags >>> 5) & 0xF] || 'keep';
            const failOp = STENCIL_OP_MAP[(stencilFlags >>> 9) & 0xF] || 'keep';
            const depthFailOp = STENCIL_OP_MAP[(stencilFlags >>> 13) & 0xF] || 'keep';
            depthStencil.stencilReadMask = stencilMasks & 0xFF;
            depthStencil.stencilWriteMask = (stencilMasks >>> 8) & 0xFF;
            depthStencil.stencilFront = { compare: cmp, passOp, failOp, depthFailOp };
            depthStencil.stencilBack = { compare: cmp, passOp, failOp, depthFailOp };
        }
    }

    let kind;
    let layout;
    if (bindingModel === 3) {
        kind = 'fullscreen';
        layout = fullscreenPipelineLayout;
    } else if (bindingModel === 2) {
        kind = 'post';
        layout = postPipelineLayout;
    } else if (bindingModel === 1) {
        kind = 'main';
        layout = mainPipelineLayout;
    } else {
        const isPost = vertexLayout === 0 || vertexLayout === 3;
        kind = isPost ? 'post' : 'main';
        layout = isPost ? postPipelineLayout : mainPipelineLayout;
    }

    const pipeline = gpuDevice.createRenderPipeline({
        layout,
        vertex: {
            module,
            entryPoint: vsEntry || 'VSMain',
            buffers: getVertexBuffersLayout(vertexLayout),
        },
        fragment: targets.length > 0 ? { module, entryPoint: fsEntry || 'PSMain', targets } : undefined,
        primitive: { topology: 'triangle-list', frontFace: 'ccw', cullMode: CULL_MAP[cullMode] || 'back' },
        depthStencil,
    });
    pipelines.set(handle, pipeline);
    pipelineKinds.set(handle, kind);
}

export function createComputePipeline(handle, wgslCode, entryPoint) {
    if (!gpuDevice || !wgslCode) return;
    const module = gpuDevice.createShaderModule({ code: wgslCode });
    computePipelines.set(handle, gpuDevice.createComputePipeline({ layout: 'auto', compute: { module, entryPoint: entryPoint || 'CSMain' } }));
}

export function destroyPipeline(handle) {
    pipelines.delete(handle);
    pipelineKinds.delete(handle);
    computePipelines.delete(handle);
}

export function beginFrame() {
    pendingEncoders = [];
}

function getOrCreateMainGroup0BindGroup(cbHandle, boneHandle, prevBoneHandle, lightingCbHandle) {
    const lcbKey = lightingCbHandle || 0;
    let m1 = mainGroup0BindGroups.get(cbHandle);
    if (!m1) { m1 = new Map(); mainGroup0BindGroups.set(cbHandle, m1); }
    let m2 = m1.get(boneHandle);
    if (!m2) { m2 = new Map(); m1.set(boneHandle, m2); }
    let m3 = m2.get(prevBoneHandle);
    if (!m3) { m3 = new Map(); m2.set(prevBoneHandle, m3); }
    let bg = m3.get(lcbKey);
    if (bg) return bg;

    const ringBuf = buffers.get(rootConstantRingHandle);
    const cbBuf = buffers.get(cbHandle);
    const boneBuf = buffers.get(boneHandle);
    const prevBoneBuf = buffers.get(prevBoneHandle);
    const lightBuf = lcbKey !== 0 ? buffers.get(lcbKey) : defaultLightingCbBuffer;
    if (!ringBuf || !cbBuf || !boneBuf || !prevBoneBuf || !lightBuf || !gpuDevice || !mainGroup0Layout) return null;

    const ringSize = Math.min(bufferSizes.get(rootConstantRingHandle) || 256, 256);
    const cbSize = Math.min(bufferSizes.get(cbHandle) || 1536, 1536);
    const boneSize = Math.min(bufferSizes.get(boneHandle) || 8192, 8192);
    const prevBoneSize = Math.min(bufferSizes.get(prevBoneHandle) || 8192, 8192);
    const lightSize = lcbKey !== 0 ? Math.min(bufferSizes.get(lcbKey) || 768, 768) : 768;

    bg = gpuDevice.createBindGroup({
        layout: mainGroup0Layout,
        entries: [
            { binding: 0, resource: { buffer: ringBuf, offset: 0, size: ringSize } },
            { binding: 1, resource: { buffer: cbBuf, offset: 0, size: cbSize } },
            { binding: 2, resource: { buffer: boneBuf, offset: 0, size: boneSize } },
            { binding: 3, resource: { buffer: prevBoneBuf, offset: 0, size: prevBoneSize } },
            { binding: 4, resource: { buffer: lightBuf, offset: 0, size: lightSize } },
        ],
    });
    m3.set(lcbKey, bg);
    return bg;
}

function getOrCreateLightingGroup2BindGroup(shadowHandle, iblHandle, giHandle) {
    const sKey = shadowHandle || 0;
    const iKey = iblHandle || 0;
    const gKey = giHandle || 0;
    let m1 = lightingGroup2BindGroups.get(sKey);
    if (!m1) { m1 = new Map(); lightingGroup2BindGroups.set(sKey, m1); }
    let m2 = m1.get(iKey);
    if (!m2) { m2 = new Map(); m1.set(iKey, m2); }
    let bg = m2.get(gKey);
    if (bg) return bg;

    if (!gpuDevice || !lightingGroup2Layout) return null;
    const shadowView = (sKey !== 0 && textureViews.get(sKey)) || defaultDepthView;
    const iblView = (iKey !== 0 && textureViews.get(iKey)) || defaultZeroRgba16fView;
    const giView = (gKey !== 0 && textureViews.get(gKey)) || defaultZeroRgba16fView;

    bg = gpuDevice.createBindGroup({
        layout: lightingGroup2Layout,
        entries: [
            { binding: 0, resource: shadowView },
            { binding: 1, resource: pointClampSampler },
            { binding: 2, resource: iblView },
            { binding: 3, resource: linearClampSampler },
            { binding: 4, resource: giView },
        ],
    });
    m2.set(gKey, bg);
    return bg;
}

function getOrCreateFullscreenGroup0BindGroup(lightingCbHandle) {
    const lcbKey = lightingCbHandle || 0;
    let bg = fullscreenGroup0BindGroups.get(lcbKey);
    if (bg) return bg;

    const ringBuf = buffers.get(rootConstantRingHandle);
    const lightBuf = lcbKey !== 0 ? buffers.get(lcbKey) : defaultLightingCbBuffer;
    if (!ringBuf || !lightBuf || !gpuDevice || !fullscreenGroup0Layout) return null;

    const ringSize = Math.min(bufferSizes.get(rootConstantRingHandle) || 256, 256);
    const lightSize = lcbKey !== 0 ? Math.min(bufferSizes.get(lcbKey) || 768, 768) : 768;

    bg = gpuDevice.createBindGroup({
        layout: fullscreenGroup0Layout,
        entries: [
            { binding: 0, resource: { buffer: ringBuf, offset: 0, size: ringSize } },
            { binding: 1, resource: { buffer: lightBuf, offset: 0, size: lightSize } },
        ],
    });
    fullscreenGroup0BindGroups.set(lcbKey, bg);
    return bg;
}

function getOrCreateFullscreenGroup1BindGroup(t0, t1, t2, t3) {
    const k0 = t0 || 0;
    const k1 = t1 || 0;
    const k2 = t2 || 0;
    const k3 = t3 || 0;
    let m1 = fullscreenGroup1BindGroups.get(k0);
    if (!m1) { m1 = new Map(); fullscreenGroup1BindGroups.set(k0, m1); }
    let m2 = m1.get(k1);
    if (!m2) { m2 = new Map(); m1.set(k1, m2); }
    let m3 = m2.get(k2);
    if (!m3) { m3 = new Map(); m2.set(k2, m3); }
    let bg = m3.get(k3);
    if (bg) return bg;

    if (!gpuDevice || !fullscreenGroup1Layout) return null;
    const v0 = (k0 !== 0 && textureViews.get(k0)) || defaultZeroRgba16fView;
    const v1 = (k1 !== 0 && textureViews.get(k1)) || defaultZeroRgba16fView;
    const v2 = (k2 !== 0 && textureViews.get(k2)) || defaultZeroRgba16fView;
    const v3 = (k3 !== 0 && textureViews.get(k3)) || defaultZeroRgba16fView;

    bg = gpuDevice.createBindGroup({
        layout: fullscreenGroup1Layout,
        entries: [
            { binding: 0, resource: v0 },
            { binding: 1, resource: v1 },
            { binding: 2, resource: v2 },
            { binding: 3, resource: v3 },
            { binding: 4, resource: pointClampSampler },
            { binding: 5, resource: linearClampSampler },
        ],
    });
    m3.set(k3, bg);
    return bg;
}

function getOrCreatePostGroup0BindGroup() {
    if (postGroup0BindGroup) return postGroup0BindGroup;
    const ringBuf = buffers.get(rootConstantRingHandle);
    if (!ringBuf || !gpuDevice || !postGroup0Layout) return null;
    const ringSize = Math.min(bufferSizes.get(rootConstantRingHandle) || 256, 256);
    postGroup0BindGroup = gpuDevice.createBindGroup({
        layout: postGroup0Layout,
        entries: [
            { binding: 0, resource: { buffer: ringBuf, offset: 0, size: ringSize } },
        ],
    });
    return postGroup0BindGroup;
}

function getOrCreateTextureBindGroup(texHandle) {
    if (!texHandle) return defaultWhiteTextureBindGroup;
    let bg = textureBindGroups.get(texHandle);
    if (bg) return bg;
    const view = textureViews.get(texHandle);
    if (!view || !gpuDevice || !textureBindGroupLayout) return defaultWhiteTextureBindGroup;
    bg = gpuDevice.createBindGroup({
        layout: textureBindGroupLayout,
        entries: [
            { binding: 0, resource: view },
            { binding: 1, resource: linearClampSampler },
            { binding: 2, resource: pointClampSampler },
            { binding: 3, resource: linearWrapSampler },
            { binding: 4, resource: pointWrapSampler },
        ],
    });
    textureBindGroups.set(texHandle, bg);
    return bg;
}

function materialTextureView(texHandle) {
    if (texHandle) {
        const view = textureViews.get(texHandle);
        if (view) return view;
    }
    if (!defaultWhiteView) defaultWhiteView = defaultWhiteTexture.createView();
    return defaultWhiteView;
}

function getOrCreateMaterialBindGroup(baseHandle, normalHandle, metalRoughHandle, emissiveHandle) {
    if (!gpuDevice || !materialBindGroupLayout) return null;
    const key = baseHandle + ',' + normalHandle + ',' + metalRoughHandle + ',' + emissiveHandle;
    let bg = materialBindGroups.get(key);
    if (bg) return bg;
    bg = gpuDevice.createBindGroup({
        layout: materialBindGroupLayout,
        entries: [
            { binding: 0, resource: materialTextureView(baseHandle) },
            { binding: 1, resource: linearSampler },
            { binding: 2, resource: materialTextureView(normalHandle) },
            { binding: 3, resource: materialTextureView(metalRoughHandle) },
            { binding: 4, resource: materialTextureView(emissiveHandle) },
        ],
    });
    materialBindGroups.set(key, bg);
    return bg;
}

function passUsesExplicitPipeline(dv, startPos) {
    let p = startPos;
    while (p < dv.byteLength) {
        const op = dv.getUint8(p++);
        switch (op) {
            case 2: return false; // EndRenderPass
            case 3: p += 24; break;
            case 4: p += 16; break;
            case 5: return true; // SetPipeline
            case 6: p += 4; break;
            case 7: p += 12; break;
            case 8:
            case 9:
            case 10: p += 16; break;
            case 11: p += 8; break;
            case 12: p += 16; break;
            case 13: p += 9; break;
            case 14: return false; // DrawIndexedInstanced before SetPipeline -> fallback cube pipeline
            case 15: return false;
            default: return false;
        }
    }
    return false;
}

export function submitCommandStream(streamView) {
    if (!gpuDevice || !gpuContext || streamView.byteLength === 0) return;
    const bytes = copyMemoryViewToScratch(streamView, true);
    const dv = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
    let pos = 0;

    const encoder = gpuDevice.createCommandEncoder();
    let pass = null;
    let currentPipeline = null;
    let currentPipelineKind = null;

    let ringOffset = 0;
    let cbHandle = 0;
    let cbOffset = 0;
    let lightingCbHandle = 0;
    let lightingCbOffset = 0;
    let boneHandle = 0;
    let boneOffset = 0;
    let prevBoneHandle = 0;
    let prevBoneOffset = 0;
    // Slots 0-3 follow the register layout (base color, shadow, IBL, GI); slots 4-6 are normal, metal-rough and emissive.
    const boundTex = [0, 0, 0, 0, 0, 0, 0, 0];
    let group0Dirty = true;
    let group1Dirty = true;
    let group2Dirty = true;

    function flushBindGroups() {
        if (!pass || !currentPipeline) return;
        if (currentPipelineKind === 'post') {
            if (group0Dirty) {
                const bg0 = getOrCreatePostGroup0BindGroup();
                if (bg0) pass.setBindGroup(0, bg0, [ringOffset]);
                group0Dirty = false;
            }
            if (group1Dirty) {
                const bg1 = getOrCreateTextureBindGroup(boundTex[0]);
                if (bg1) pass.setBindGroup(1, bg1);
                group1Dirty = false;
            }
        } else if (currentPipelineKind === 'fullscreen') {
            if (group0Dirty) {
                const bg0 = getOrCreateFullscreenGroup0BindGroup(lightingCbHandle);
                const lOff = lightingCbHandle !== 0 ? lightingCbOffset : 0;
                if (bg0) pass.setBindGroup(0, bg0, [ringOffset, lOff]);
                group0Dirty = false;
            }
            if (group1Dirty) {
                const bg1 = getOrCreateFullscreenGroup1BindGroup(boundTex[0], boundTex[1], boundTex[2], boundTex[3]);
                if (bg1) pass.setBindGroup(1, bg1);
                group1Dirty = false;
            }
        } else {
            if (group0Dirty) {
                const bg0 = getOrCreateMainGroup0BindGroup(cbHandle, boneHandle, prevBoneHandle, lightingCbHandle);
                const lOff = lightingCbHandle !== 0 ? lightingCbOffset : 0;
                if (bg0) pass.setBindGroup(0, bg0, [ringOffset, cbOffset, boneOffset, prevBoneOffset, lOff]);
                group0Dirty = false;
            }
            if (group1Dirty) {
                const bg1 = getOrCreateMaterialBindGroup(boundTex[0], boundTex[4], boundTex[5], boundTex[6]);
                if (bg1) pass.setBindGroup(1, bg1);
                group1Dirty = false;
            }
            if (group2Dirty) {
                const bg2 = getOrCreateLightingGroup2BindGroup(boundTex[1], boundTex[2], boundTex[3]);
                if (bg2) pass.setBindGroup(2, bg2);
                group2Dirty = false;
            }
        }
    }

    while (pos < dv.byteLength) {
        const op = dv.getUint8(pos++);
        switch (op) {
            case 1: { // BeginRenderPass
                const colorCount = dv.getUint8(pos++);
                const colorAttachments = [];
                for (let i = 0; i < colorCount; i++) {
                    const texHandle = dv.getUint32(pos, true); pos += 4;
                    const clearFlag = dv.getUint8(pos++);
                    let clearValue = { r: 0, g: 0, b: 0, a: 1 };
                    if (clearFlag !== 0) {
                        clearValue = {
                            r: dv.getFloat32(pos, true),
                            g: dv.getFloat32(pos + 4, true),
                            b: dv.getFloat32(pos + 8, true),
                            a: dv.getFloat32(pos + 12, true),
                        };
                        pos += 16;
                    }
                    const view = texHandle === swapChainTextureHandle
                        ? gpuContext.getCurrentTexture().createView()
                        : textureViews.get(texHandle);
                    if (view) {
                        colorAttachments.push({
                            view,
                            clearValue,
                            loadOp: clearFlag !== 0 ? 'clear' : 'load',
                            storeOp: 'store',
                        });
                    }
                }
                const depthHandle = dv.getUint32(pos, true); pos += 4;
                let depthStencilAttachment = undefined;
                if (depthHandle !== 0) {
                    const depthClear = dv.getUint8(pos++);
                    let depthClearValue = 1.0;
                    let stencilClearValue = 0;
                    if (depthClear !== 0) {
                        depthClearValue = dv.getFloat32(pos, true); pos += 4;
                        stencilClearValue = dv.getUint8(pos++);
                    }
                    const dView = textureViews.get(depthHandle);
                    if (dView) {
                        const dFmt = textureFormats.get(depthHandle) || '';
                        depthStencilAttachment = {
                            view: dView,
                            depthClearValue,
                            depthLoadOp: depthClear !== 0 ? 'clear' : 'load',
                            depthStoreOp: 'store',
                        };
                        if (dFmt.includes('stencil')) {
                            depthStencilAttachment.stencilClearValue = stencilClearValue;
                            depthStencilAttachment.stencilLoadOp = depthClear !== 0 ? 'clear' : 'load';
                            depthStencilAttachment.stencilStoreOp = 'store';
                        }
                    }
                } else if (fallbackDepthTexture && colorAttachments.length > 0 && !passUsesExplicitPipeline(dv, pos)) {
                    depthStencilAttachment = {
                        view: fallbackDepthTexture.createView(),
                        depthClearValue: 1.0,
                        depthLoadOp: 'clear',
                        depthStoreOp: 'store',
                    };
                }
                pass = encoder.beginRenderPass({ colorAttachments, depthStencilAttachment });
                currentPipeline = null;
                currentPipelineKind = null;
                boundTex.fill(0);
                group0Dirty = true;
                group1Dirty = true;
                group2Dirty = true;
                break;
            }
            case 2: // EndRenderPass
                if (pass) { pass.end(); pass = null; }
                break;
            case 3: { // SetViewport
                const x = dv.getFloat32(pos, true);
                const y = dv.getFloat32(pos + 4, true);
                const w = dv.getFloat32(pos + 8, true);
                const h = dv.getFloat32(pos + 12, true);
                const minD = dv.getFloat32(pos + 16, true);
                const maxD = dv.getFloat32(pos + 20, true);
                pos += 24;
                if (pass) pass.setViewport(x, y, w, h, minD, maxD);
                break;
            }
            case 4: { // SetScissor
                const l = dv.getInt32(pos, true);
                const t = dv.getInt32(pos + 4, true);
                const r = dv.getInt32(pos + 8, true);
                const b = dv.getInt32(pos + 12, true);
                pos += 16;
                if (pass) pass.setScissorRect(l, t, Math.max(0, r - l), Math.max(0, b - t));
                break;
            }
            case 5: { // SetPipeline
                const handle = dv.getUint32(pos, true); pos += 4;
                const p = pipelines.get(handle);
                if (p && pass) {
                    pass.setPipeline(p);
                    currentPipeline = p;
                    currentPipelineKind = pipelineKinds.get(handle) || 'main';
                    group0Dirty = true;
                    group1Dirty = true;
                    group2Dirty = true;
                }
                break;
            }
            case 6: { // SetStencilReference
                const refVal = dv.getUint32(pos, true); pos += 4;
                if (pass) pass.setStencilReference(refVal);
                break;
            }
            case 7: { // SetRootConstants (dynamic offset in rootConstantRingHandle)
                const _slot = dv.getUint32(pos, true);
                ringOffset = dv.getUint32(pos + 4, true);
                const _byteLen = dv.getUint32(pos + 8, true);
                pos += 12;
                group0Dirty = true;
                break;
            }
            case 8: { // SetConstantBuffer
                const slot = dv.getUint32(pos, true);
                const handle = dv.getUint32(pos + 4, true);
                const offset = dv.getUint32(pos + 8, true);
                pos += 16;
                if (slot === 8) {
                    lightingCbHandle = handle;
                    lightingCbOffset = offset;
                } else {
                    cbHandle = handle;
                    cbOffset = offset;
                }
                group0Dirty = true;
                break;
            }
            case 9: { // SetShaderResourceBuffer
                const slot = dv.getUint32(pos, true);
                const bufHandle = dv.getUint32(pos + 4, true);
                const bufOffset = dv.getUint32(pos + 8, true);
                pos += 16;
                if (slot === 2) {
                    boneHandle = bufHandle;
                    boneOffset = bufOffset;
                } else if (slot === 3) {
                    prevBoneHandle = bufHandle;
                    prevBoneOffset = bufOffset;
                }
                group0Dirty = true;
                break;
            }
            case 10: // SetUnorderedAccessBuffer
                pos += 16;
                break;
            case 11: { // SetTexture
                const slot = dv.getUint32(pos, true);
                const texHandle = dv.getUint32(pos + 4, true);
                pos += 8;
                if (slot < boundTex.length) {
                    boundTex[slot] = texHandle;
                    group1Dirty = true;
                    if (slot >= 1 && slot <= 3) group2Dirty = true;
                }
                break;
            }
            case 12: { // SetVertexBuffer
                const slot = dv.getUint32(pos, true);
                const handle = dv.getUint32(pos + 4, true);
                const _stride = dv.getUint32(pos + 8, true);
                const offset = dv.getUint32(pos + 12, true);
                pos += 16;
                const buf = buffers.get(handle);
                if (pass && buf) pass.setVertexBuffer(slot, buf, offset);
                break;
            }
            case 13: { // SetIndexBuffer
                const handle = dv.getUint32(pos, true);
                const fmtId = dv.getUint8(pos + 4);
                const offset = dv.getUint32(pos + 5, true);
                pos += 9;
                const buf = buffers.get(handle);
                if (pass && buf) pass.setIndexBuffer(buf, fmtId === 10 ? 'uint16' : 'uint32', offset);
                break;
            }
            case 14: { // DrawIndexedInstanced
                const indexCount = dv.getUint32(pos, true);
                const instanceCount = dv.getUint32(pos + 4, true);
                const startIndex = dv.getUint32(pos + 8, true);
                const baseVertex = dv.getInt32(pos + 12, true);
                const startInstance = dv.getUint32(pos + 16, true);
                pos += 20;
                if (pass) {
                    if (!currentPipeline && fallbackPipeline && fallbackBindGroup) {
                        pass.setPipeline(fallbackPipeline);
                        pass.setBindGroup(0, fallbackBindGroup);
                        pass.setVertexBuffer(0, cubeVertexBuf);
                        pass.setIndexBuffer(cubeIndexBuf, 'uint16');
                    } else {
                        flushBindGroups();
                    }
                    pass.drawIndexed(indexCount, instanceCount, startIndex, baseVertex, startInstance);
                }
                break;
            }
            case 15: { // DrawInstanced
                const vertexCount = dv.getUint32(pos, true);
                const instanceCount = dv.getUint32(pos + 4, true);
                const startVertex = dv.getUint32(pos + 8, true);
                const startInstance = dv.getUint32(pos + 12, true);
                pos += 16;
                if (pass) {
                    flushBindGroups();
                    pass.draw(vertexCount, instanceCount, startVertex, startInstance);
                }
                break;
            }
            case 16: // DrawIndexedIndirect
            case 17: // DrawIndirect
                pos += 12;
                break;
            case 18: // Dispatch
                pos += 12;
                break;
            case 19: // DispatchIndirect
                pos += 8;
                break;
            case 20: // CopyBuffer
                pos += 32;
                break;
            case 21: // CopyTexture
                pos += 8;
                break;
            default:
                pos = dv.byteLength;
                break;
        }
    }

    if (pass) pass.end();
    pendingEncoders.push(encoder.finish());
}

export function submitAndPresent() {
    if (!gpuDevice || pendingEncoders.length === 0) return;
    gpuDevice.queue.submit(pendingEncoders);
    pendingEncoders = [];
}
