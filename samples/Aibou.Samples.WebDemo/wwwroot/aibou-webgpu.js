// Real WebGPU backend bridge for Aibou.Rhi.WebGpu (BrowserWebGpuBridge [JSImport] target)

let gpuAdapter = null;
let gpuDevice = null;
let gpuContext = null;
let canvasFormat = 'bgra8unorm';
let depthTexture = null;
let canvasWidth = 1280;
let canvasHeight = 720;

const buffers = new Map();
let cameraBufHandle = 1;
let instanceBufHandle = 2;
let cubeVertexBuf = null;
let cubeIndexBuf = null;
let renderPipeline = null;
let bindGroup = null;
let bindGroupLayout = null;

let currentClear = { r: 0.05, g: 0.07, b: 0.12, a: 1.0 };
let pendingDraw = null;

const WGSL_SHADER = /* wgsl */`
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

    // Subtle atmospheric depth fog
    let dist = length(cam.camPosTime.xyz - input.worldPos);
    let fog = clamp((dist - 28.0) / 55.0, 0.0, 0.75);
    let bg = vec3<f32>(0.05, 0.07, 0.12);
    return vec4<f32>(mix(lit, bg, fog), 1.0);
}
`;

// Unit cube with flat face normals (24 verts, 36 indices)
const CUBE_VERTS = new Float32Array([
    // +Z
    -0.5,-0.5, 0.5,  0, 0, 1,   0.5,-0.5, 0.5,  0, 0, 1,   0.5, 0.5, 0.5,  0, 0, 1,  -0.5, 0.5, 0.5,  0, 0, 1,
    // -Z
     0.5,-0.5,-0.5,  0, 0,-1,  -0.5,-0.5,-0.5,  0, 0,-1,  -0.5, 0.5,-0.5,  0, 0,-1,   0.5, 0.5,-0.5,  0, 0,-1,
    // +X
     0.5,-0.5, 0.5,  1, 0, 0,   0.5,-0.5,-0.5,  1, 0, 0,   0.5, 0.5,-0.5,  1, 0, 0,   0.5, 0.5, 0.5,  1, 0, 0,
    // -X
    -0.5,-0.5,-0.5, -1, 0, 0,  -0.5,-0.5, 0.5, -1, 0, 0,  -0.5, 0.5, 0.5, -1, 0, 0,  -0.5, 0.5,-0.5, -1, 0, 0,
    // +Y
    -0.5, 0.5, 0.5,  0, 1, 0,   0.5, 0.5, 0.5,  0, 1, 0,   0.5, 0.5,-0.5,  0, 1, 0,  -0.5, 0.5,-0.5,  0, 1, 0,
    // -Y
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
    recreateDepthTexture();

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

    const shaderModule = gpuDevice.createShaderModule({ code: WGSL_SHADER });
    bindGroupLayout = gpuDevice.createBindGroupLayout({
        entries: [
            { binding: 0, visibility: GPUShaderStage.VERTEX | GPUShaderStage.FRAGMENT, buffer: { type: 'uniform' } },
            { binding: 1, visibility: GPUShaderStage.VERTEX, buffer: { type: 'read-only-storage' } },
        ],
    });

    renderPipeline = gpuDevice.createRenderPipeline({
        layout: gpuDevice.createPipelineLayout({ bindGroupLayouts: [bindGroupLayout] }),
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
    recreateDepthTexture();
}

function recreateDepthTexture() {
    if (depthTexture) depthTexture.destroy();
    depthTexture = gpuDevice.createTexture({
        size: [canvasWidth, canvasHeight],
        format: 'depth24plus',
        usage: GPUTextureUsage.RENDER_ATTACHMENT,
    });
}

function rebuildBindGroupIfReady() {
    const camBuf = buffers.get(cameraBufHandle);
    const instBuf = buffers.get(instanceBufHandle);
    if (!camBuf || !instBuf || !gpuDevice || !bindGroupLayout) return;
    bindGroup = gpuDevice.createBindGroup({
        layout: bindGroupLayout,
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

export function configureSurface(canvasId, width, height) {
    resizeWebGpu(width, height);
}

export function createBuffer(handle, sizeBytes, usageFlags) {
    if (!gpuDevice) return;
    const isUniform = (usageFlags & 4) !== 0;
    const gpuUsage = (isUniform ? GPUBufferUsage.UNIFORM : GPUBufferUsage.STORAGE) | GPUBufferUsage.COPY_DST;
    const alignedSize = Math.max(256, (sizeBytes + 15) & ~15);
    const buf = gpuDevice.createBuffer({ size: alignedSize, usage: gpuUsage });
    buffers.set(handle, buf);
    if (isUniform) cameraBufHandle = handle;
    else instanceBufHandle = handle;
    rebuildBindGroupIfReady();
}

export function destroyBuffer(handle) {
    const buf = buffers.get(handle);
    if (buf) { buf.destroy(); buffers.delete(handle); }
}

export function writeBuffer(handle, data, byteLength, dstOffset) {
    const buf = buffers.get(handle);
    if (!buf || !gpuDevice) return;
    gpuDevice.queue.writeBuffer(buf, dstOffset, data.buffer, data.byteOffset, byteLength);
}

export function createTexture(handle, width, height) {}
export function destroyTexture(handle) {}
export function createGraphicsPipeline(handle) {}

export function beginFrame() {
    pendingDraw = null;
}

export function recordClear(r, g, b, a) {
    currentClear = { r, g, b, a };
}

export function recordDrawInstanced(indexCount, instanceCount) {
    pendingDraw = { indexCount, instanceCount };
}

export function submitAndPresent() {
    if (!gpuDevice || !gpuContext || !renderPipeline || !bindGroup || !pendingDraw) return;

    const encoder = gpuDevice.createCommandEncoder();
    const view = gpuContext.getCurrentTexture().createView();
    const pass = encoder.beginRenderPass({
        colorAttachments: [{
            view,
            clearValue: currentClear,
            loadOp: 'clear',
            storeOp: 'store',
        }],
        depthStencilAttachment: {
            view: depthTexture.createView(),
            depthClearValue: 1.0,
            depthLoadOp: 'clear',
            depthStoreOp: 'store',
        },
    });

    pass.setPipeline(renderPipeline);
    pass.setBindGroup(0, bindGroup);
    pass.setVertexBuffer(0, cubeVertexBuf);
    pass.setIndexBuffer(cubeIndexBuf, 'uint16');
    pass.drawIndexed(pendingDraw.indexCount, pendingDraw.instanceCount);
    pass.end();

    gpuDevice.queue.submit([encoder.finish()]);
}
