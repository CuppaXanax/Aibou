import { state } from './state.js';
import { copyMemoryViewToScratch } from './resources.js';
import { FORMAT_MAP, VERTEX_FORMAT_MAP, BLEND_FACTOR_MAP, BLEND_OP_MAP, SAMPLE_TYPE_MAP, SAMPLER_TYPE_MAP, COMPARE_MAP, STENCIL_OP_MAP, CULL_MAP, TOPOLOGY_MAP } from './formats.js';
import type { BindingManifestEntry, MemoryView, PipelineKind } from './types.js';

const deviceModules = new WeakMap<GPUDevice, Map<string, GPUShaderModule>>();
let warmup: Promise<void>[] | undefined;
const pending = new Map<number, object>();

function shaderModule(device: GPUDevice, code: string) {
    let modules = deviceModules.get(device);
    if (!modules) {
        modules = new Map();
        deviceModules.set(device, modules);
    }
    const cached = modules.get(code);
    if (cached) return cached;
    const module = device.createShaderModule({ code });
    if (modules.size >= 128) modules.delete(modules.keys().next().value!);
    modules.set(code, module);
    return module;
}

// Keep collecting pipeline jobs until managed initialization completes.
export async function warmupPipelines(setup: () => void | Promise<void>) {
    if (warmup) throw new Error('Pipeline warmup is already in progress.');
    const jobs: Promise<void>[] = [];
    warmup = jobs;
    try {
        const initialization = setup();
        if (initialization) await initialization;
    } catch (error) {
        await Promise.allSettled(jobs);
        throw error;
    } finally {
        warmup = undefined;
    }
    await Promise.all(jobs);
}

function enqueue<T>(handle: number, job: Promise<T>, pipelines: Map<number, T>) {
    const token = {};
    pending.set(handle, token);
    warmup!.push(job.then(pipeline => {
        if (pending.get(handle) === token) pipelines.set(handle, pipeline);
    }).finally(() => {
        if (pending.get(handle) === token) pending.delete(handle);
    }));
}

function decodeVertexBuffersLayout(vertexElementsView: MemoryView | null, vertexStrideBytes: number) {
    if (!vertexElementsView || vertexElementsView.byteLength === 0) {
        return { buffers: [], elementCount: 0 };
    }
    const bytes = copyMemoryViewToScratch(vertexElementsView, false);
    const dv = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
    const elementCount = Math.floor(bytes.byteLength / 8);
    const attributes: GPUVertexAttribute[] = [];
    for (let i = 0; i < elementCount; i++) {
        const off = i * 8;
        const shaderLocation = dv.getUint16(off, true);
        const fmtId = bytes[off + 2]!;
        const offset = dv.getUint32(off + 4, true);
        attributes.push({
            shaderLocation,
            offset,
            format: VERTEX_FORMAT_MAP[fmtId] || 'float32x3',
        });
    }
    return {
        buffers: [{ arrayStride: vertexStrideBytes, attributes }],
        elementCount,
    };
}

function decodeTargetBlends(targetBlendsView: MemoryView | null) {
    const result: { writeMask: GPUColorWriteFlags; blend?: GPUBlendState }[] = [];
    if (!targetBlendsView || targetBlendsView.byteLength === 0) return result;
    const bytes = copyMemoryViewToScratch(targetBlendsView, false);
    const count = Math.floor(bytes.byteLength / 8);
    for (let i = 0; i < count; i++) {
        const off = i * 8;
        const enabled = bytes[off]! !== 0;
        const writeMask = bytes[off + 7]!;
        const colorOp = BLEND_OP_MAP[bytes[off + 3]!] || 'add';
        const alphaOp = BLEND_OP_MAP[bytes[off + 6]!] || 'add';
        const colorMinMax = colorOp === 'min' || colorOp === 'max';
        const alphaMinMax = alphaOp === 'min' || alphaOp === 'max';
        const blend = enabled
            ? {
                color: {
                    srcFactor: colorMinMax ? 'one' : (BLEND_FACTOR_MAP[bytes[off + 1]!] || 'one'),
                    dstFactor: colorMinMax ? 'one' : (BLEND_FACTOR_MAP[bytes[off + 2]!] || 'zero'),
                    operation: colorOp,
                },
                alpha: {
                    srcFactor: alphaMinMax ? 'one' : (BLEND_FACTOR_MAP[bytes[off + 4]!] || 'one'),
                    dstFactor: alphaMinMax ? 'one' : (BLEND_FACTOR_MAP[bytes[off + 5]!] || 'zero'),
                    operation: alphaOp,
                },
            }
            : undefined;
        result.push({ writeMask, ...(blend && { blend }) });
    }
    return result;
}



function getOrCreateDynamicPipelineLayout(bindingEntriesView: MemoryView | null, includeEmpty = false) {
    if (!state.gpuDevice) return null;
    if (!bindingEntriesView || bindingEntriesView.byteLength === 0) {
        if (!includeEmpty) return null;
        return {
            layout: state.gpuDevice.createPipelineLayout({ bindGroupLayouts: [] }),
            groupLayouts: [],
            entriesByGroup: [],
        };
    }
    const bytes = copyMemoryViewToScratch(bindingEntriesView, false);
    if (bytes.byteLength % 16 !== 0) throw new Error('Invalid WebGPU shader binding manifest length.');
    const count = bytes.byteLength / 16;
    if (count === 0) return null;

    const groups = new Map<number, { entry: GPUBindGroupLayoutEntry; key: string; manifest: BindingManifestEntry }[]>();
    let maxGroup = 0;
    const addresses = new Set<string>();
    for (let i = 0; i < count; i++) {
        const off = i * 16;
        const manifestView = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
        const manifest: BindingManifestEntry = {
            group: bytes[off]!,
            binding: bytes[off + 1]!,
            kind: bytes[off + 2]!,
            sampleType: bytes[off + 3]!,
            visibility: bytes[off + 4]!,
            hasDynamicOffset: bytes[off + 5]! !== 0,
            samplerType: bytes[off + 6]!,
            byteSize: manifestView.getUint32(off + 7, true),
            storageFormat: manifestView.getUint32(off + 11, true),
            storageReadWrite: bytes[off + 15]! !== 0,
        };
        const { group, binding, kind, sampleType, hasDynamicOffset, samplerType, byteSize, storageFormat, storageReadWrite } = manifest;
        const address = `${group}:${binding}`;
        if (addresses.has(address)) throw new Error(`Duplicate WebGPU shader binding ${address}.`);
        addresses.add(address);
        if (group >= state.gpuDevice.limits.maxBindGroups) {
            throw new Error(`WebGPU shader binding group ${group} exceeds maxBindGroups.`);
        }
        if (binding >= state.gpuDevice.limits.maxBindingsPerBindGroup) {
            throw new Error(`WebGPU shader binding ${address} exceeds maxBindingsPerBindGroup.`);
        }
        const visBits = manifest.visibility;
        if (group > maxGroup) maxGroup = group;

        if ((visBits & ~7) !== 0) throw new Error(`WebGPU does not support shader visibility flags ${visBits}.`);
        let visibility = 0;
        if ((visBits & 1) !== 0) visibility |= GPUShaderStage.VERTEX;
        if ((visBits & 2) !== 0) visibility |= GPUShaderStage.FRAGMENT;
        if ((visBits & 4) !== 0) visibility |= GPUShaderStage.COMPUTE;
        if (visibility === 0) throw new Error(`WebGPU shader binding ${address} has no visible stage.`);

        const entry: GPUBindGroupLayoutEntry = { binding, visibility };
        if (kind === 0) {
            entry.buffer = { type: 'uniform', hasDynamicOffset, ...(byteSize > 0 && { minBindingSize: byteSize }) };
        } else if (kind === 1) {
            entry.buffer = { type: 'read-only-storage', hasDynamicOffset, ...(byteSize > 0 && { minBindingSize: byteSize }) };
        } else if (kind === 2) {
            entry.buffer = { type: 'storage', hasDynamicOffset, ...(byteSize > 0 && { minBindingSize: byteSize }) };
        } else if (kind === 3) {
            entry.texture = { sampleType: SAMPLE_TYPE_MAP[sampleType] || 'float' };
        } else if (kind === 4) {
            entry.texture = { sampleType: 'depth' };
        } else if (kind === 5) {
            entry.sampler = { type: SAMPLER_TYPE_MAP[samplerType] || 'filtering' };
        } else if (kind === 6) {
            entry.sampler = { type: SAMPLER_TYPE_MAP[samplerType] || 'comparison' };
        } else if (kind === 7) {
            const format = FORMAT_MAP[storageFormat];
            if (![1, 4, 6, 7, 11].includes(storageFormat) || !format) {
                throw new Error(`Unsupported WebGPU storage texture format ${storageFormat} at ${address}.`);
            }
            entry.storageTexture = {
                access: storageReadWrite ? 'read-write' : 'write-only',
                format,
                viewDimension: '2d',
            };
        } else {
            throw new Error(`Unknown WebGPU shader binding kind ${kind} at ${address}.`);
        }

        let list = groups.get(group);
        if (!list) { list = []; groups.set(group, list); }
        list.push({
            entry,
            manifest,
            key: `${binding}:${kind}:${sampleType}:${samplerType}:${visibility}:${hasDynamicOffset ? 1 : 0}:${byteSize}:${storageFormat}:${storageReadWrite ? 1 : 0}`,
        });
    }

    const groupLayouts: GPUBindGroupLayout[] = [];
    const entriesByGroup: BindingManifestEntry[][] = [];
    const layoutKeys = [];
    for (let g = 0; g <= maxGroup; g++) {
        const items = groups.get(g) || [];
        items.sort((a, b) => a.entry.binding - b.entry.binding);
        const groupKey = items.map(x => x.key).join('|');
        let bgl = state.dynamicBindGroupLayouts.get(groupKey);
        if (!bgl) {
            bgl = state.gpuDevice.createBindGroupLayout({ entries: items.map(x => x.entry) });
            state.dynamicBindGroupLayouts.set(groupKey, bgl);
        }
        groupLayouts.push(bgl);
        entriesByGroup.push(items.map(x => x.manifest));
        layoutKeys.push(groupKey);
    }

    const pipelineKey = layoutKeys.join(';');
    let pipelineLayout = state.dynamicPipelineLayouts.get(pipelineKey);
    if (!pipelineLayout) {
        pipelineLayout = state.gpuDevice.createPipelineLayout({ bindGroupLayouts: groupLayouts });
        state.dynamicPipelineLayouts.set(pipelineKey, pipelineLayout);
    }
    return { layout: pipelineLayout, groupLayouts, entriesByGroup };
}

export function createGraphicsPipeline(handle: number, vertexWgsl: string, pixelWgsl: string, vsEntry: string, fsEntry: string, vertexElementsView: MemoryView | null, vertexStrideBytes: number, colorFormat0: number, colorFormat1: number, colorFormat2: number, colorFormat3: number, depthFormat: number, cullMode: number, targetBlendsView: MemoryView | null, depthMode: number, stencilFlags: number, stencilMasks: number, bindingModel: number, bindingEntriesView: MemoryView | null, topology: number, hasShaderLayout = false) {
    if (!state.gpuDevice || (!vertexWgsl && !pixelWgsl)) return;

    const vertexModule = shaderModule(state.gpuDevice, vertexWgsl || pixelWgsl);
    const pixelModule = pixelWgsl ? shaderModule(state.gpuDevice, pixelWgsl) : vertexModule;
    const decodedVertex = decodeVertexBuffersLayout(vertexElementsView, vertexStrideBytes);
    const decodedBlends = decodeTargetBlends(targetBlendsView);

    const targets: GPUColorTargetState[] = [];
    const formatIds = [colorFormat0, colorFormat1, colorFormat2, colorFormat3];
    for (let i = 0; i < formatIds.length; i++) {
        const fmt = FORMAT_MAP[formatIds[i]!];
        if (fmt) {
            const tb = decodedBlends[i] || decodedBlends[decodedBlends.length - 1];
            targets.push({ format: fmt, writeMask: tb?.writeMask ?? GPUColorWrite.ALL, ...(tb?.blend && { blend: tb.blend }) });
        }
    }

    const depthFmt = FORMAT_MAP[depthFormat];
    let depthStencil: GPUDepthStencilState | undefined;
    if (depthFmt && (depthMode !== 0 || (stencilFlags & 1) !== 0)) {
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

    let kind: PipelineKind;
    const dynamicLayout = getOrCreateDynamicPipelineLayout(bindingEntriesView, hasShaderLayout);
    let layout = dynamicLayout?.layout ?? null;
    if (layout) {
        kind = bindingModel === 3 ? 'fullscreen' : bindingModel === 2 ? 'post' : 'main';
    } else if (bindingModel === 3) {
        kind = 'fullscreen';
        layout = state.fullscreenPipelineLayout;
    } else if (bindingModel === 2) {
        kind = 'post';
        layout = state.postPipelineLayout;
    } else if (bindingModel === 1) {
        kind = 'main';
        layout = state.mainPipelineLayout;
    } else {
        const isPost = decodedVertex.elementCount === 0 || decodedVertex.elementCount === 3;
        kind = isPost ? 'post' : 'main';
        layout = isPost ? state.postPipelineLayout : state.mainPipelineLayout;
    }

    if (!layout) return;
    const descriptor: GPURenderPipelineDescriptor = {
        layout,
        vertex: {
            module: vertexModule,
            entryPoint: vsEntry || 'VSMain',
            buffers: decodedVertex.buffers,
        },
        ...(targets.length > 0 && { fragment: { module: pixelModule, entryPoint: fsEntry || 'PSMain', targets } }),
        primitive: { topology: TOPOLOGY_MAP[topology] || 'triangle-list', frontFace: 'ccw', cullMode: CULL_MAP[cullMode] || 'back' },
        ...(depthStencil && { depthStencil }),
    };
    if (warmup) enqueue(handle, state.gpuDevice.createRenderPipelineAsync(descriptor), state.pipelines);
    else state.pipelines.set(handle, state.gpuDevice.createRenderPipeline(descriptor));
    state.pipelineKinds.set(handle, kind);
    if (hasShaderLayout && dynamicLayout) {
        state.shaderPipelineBindings.set(handle, {
            groupLayouts: dynamicLayout.groupLayouts,
            entriesByGroup: dynamicLayout.entriesByGroup,
        });
    } else {
        state.shaderPipelineBindings.delete(handle);
    }
}

export function createComputePipeline(handle: number, wgslCode: string, entryPoint: string, bindingEntriesView: MemoryView | null, hasShaderLayout = false) {
    if (!state.gpuDevice || !wgslCode) return;
    const module = shaderModule(state.gpuDevice, wgslCode);
    const dynamicLayout = getOrCreateDynamicPipelineLayout(bindingEntriesView, hasShaderLayout);
    const layout = dynamicLayout?.layout ?? 'auto';
    const descriptor: GPUComputePipelineDescriptor = { layout, compute: { module, entryPoint: entryPoint || 'CSMain' } };
    if (warmup) enqueue(handle, state.gpuDevice.createComputePipelineAsync(descriptor), state.computePipelines);
    else state.computePipelines.set(handle, state.gpuDevice.createComputePipeline(descriptor));
    if (hasShaderLayout && dynamicLayout) {
        state.shaderPipelineBindings.set(handle, {
            groupLayouts: dynamicLayout.groupLayouts,
            entriesByGroup: dynamicLayout.entriesByGroup,
        });
    } else {
        state.shaderPipelineBindings.delete(handle);
    }
}

export function destroyPipeline(handle: number) {
    pending.delete(handle);
    state.pipelines.delete(handle);
    state.pipelineKinds.delete(handle);
    state.computePipelines.delete(handle);
    state.shaderPipelineBindings.delete(handle);
}

