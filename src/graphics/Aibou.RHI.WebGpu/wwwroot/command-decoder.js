import { state } from './state.js';
import { copyMemoryViewToScratch } from './resources.js';
import { getOrCreatePostGroup0BindGroup, getOrCreateTextureBindGroup, getOrCreateFullscreenGroup0BindGroup, getOrCreateFullscreenGroup1BindGroup, getOrCreateMainGroup0BindGroup, getOrCreateMaterialBindGroup, getOrCreateLightingGroup2BindGroup } from './bind-groups.js';
let deferredPresent = false;
let frameInProgress = false;
let latestCommandBytes = null;
const shaderResources = new Map();
function getShaderSampler(type) {
    if (!state.gpuDevice)
        throw new Error('WebGPU device is unavailable.');
    const key = `shader:${type}`;
    let sampler = shaderSamplerCache.get(key);
    if (!sampler) {
        sampler = state.gpuDevice.createSampler(type === 3
            ? { compare: 'less-equal' }
            : type === 2
                ? { magFilter: 'nearest', minFilter: 'nearest', mipmapFilter: 'nearest' }
                : { magFilter: 'linear', minFilter: 'linear', mipmapFilter: 'linear' });
        shaderSamplerCache.set(key, sampler);
    }
    return sampler;
}
const shaderSamplerCache = new Map();
function bindShaderPipelineGroups(pass, handle) {
    const info = state.shaderPipelineBindings.get(handle);
    if (!info)
        return;
    for (let group = 0; group < info.entriesByGroup.length; group++) {
        const declarations = info.entriesByGroup[group];
        if (declarations.length === 0)
            continue;
        const bindEntries = [];
        const dynamicOffsets = [];
        const keyParts = [String(handle), String(group)];
        for (const declaration of declarations) {
            const key = `${declaration.group}:${declaration.binding}`;
            const resource = shaderResources.get(key);
            if (!resource)
                throw new Error(`WebGPU shader binding ${key} has not been set.`);
            if (declaration.kind <= 2) {
                if (resource.kind !== 'buffer' || resource.resourceKind !== declaration.kind) {
                    throw new Error(`WebGPU shader binding ${key} requires buffer kind ${declaration.kind}.`);
                }
                const buffer = state.buffers.get(resource.handle);
                if (!buffer)
                    throw new Error(`WebGPU shader binding ${key} references missing buffer ${resource.handle}.`);
                const available = (state.bufferSizes.get(resource.handle) || 0) - resource.offset;
                const size = declaration.byteSize || available;
                if (size <= 0 || size > available)
                    throw new Error(`WebGPU shader binding ${key} has an invalid buffer range.`);
                if (declaration.hasDynamicOffset) {
                    bindEntries.push({ binding: declaration.binding, resource: { buffer, offset: 0, size } });
                    dynamicOffsets.push(resource.offset);
                    keyParts.push(`${key}=b${resource.handle}:d`);
                }
                else {
                    bindEntries.push({ binding: declaration.binding, resource: { buffer, offset: resource.offset, size } });
                    keyParts.push(`${key}=b${resource.handle}:${resource.offset}:${size}`);
                }
            }
            else if (declaration.kind === 5 || declaration.kind === 6) {
                if (resource.kind !== 'sampler' || resource.resourceKind !== declaration.kind) {
                    throw new Error(`WebGPU shader binding ${key} requires a sampler.`);
                }
                bindEntries.push({ binding: declaration.binding, resource: getShaderSampler(resource.samplerType) });
                keyParts.push(`${key}=s${resource.samplerType}`);
            }
            else {
                if (resource.kind !== 'texture' || resource.resourceKind !== declaration.kind ||
                    resource.writable !== (declaration.kind === 7)) {
                    throw new Error(`WebGPU shader binding ${key} requires texture kind ${declaration.kind}.`);
                }
                const view = state.textureViews.get(resource.handle);
                if (!view)
                    throw new Error(`WebGPU shader binding ${key} references missing texture ${resource.handle}.`);
                bindEntries.push({ binding: declaration.binding, resource: view });
                keyParts.push(`${key}=t${resource.handle}`);
            }
        }
        const cacheKey = keyParts.join('|');
        let bindGroup = state.shaderBindGroups.get(cacheKey);
        if (!bindGroup) {
            const layout = info.groupLayouts[group];
            if (!layout || !state.gpuDevice)
                throw new Error(`Missing WebGPU bind group layout ${group}.`);
            bindGroup = state.gpuDevice.createBindGroup({ layout, entries: bindEntries });
            state.shaderBindGroups.set(cacheKey, bindGroup);
        }
        pass.setBindGroup(group, bindGroup, dynamicOffsets);
    }
}
export function setDeferredPresent(enabled) {
    deferredPresent = enabled;
    if (!enabled) {
        latestCommandBytes = null;
        frameInProgress = false;
    }
}
function releaseFrame() {
    state.pendingEncoders.length = 0;
    while (state.pendingTextureDestruction.length)
        state.pendingTextureDestruction.pop().destroy();
}
export function beginFrame() {
    releaseFrame();
    frameInProgress = true;
}
function passUsesExplicitPipeline(dv, startPos) {
    let p = startPos;
    while (p < dv.byteLength) {
        const op = dv.getUint8(p++);
        switch (op) {
            case 2: return false; // EndRenderPass
            case 3:
                p += 24;
                break;
            case 4:
                p += 16;
                break;
            case 5: return true; // SetPipeline
            case 6:
                p += 4;
                break;
            case 7:
                p += 12;
                break;
            case 8:
            case 9:
            case 10:
                p += 16;
                break;
            case 11:
                p += 8;
                break;
            case 12:
                p += 16;
                break;
            case 13:
                p += 9;
                break;
            case 24:
                p += 21;
                break;
            case 25:
                p += 13;
                break;
            case 26:
                p += 9;
                break;
            case 14: return false; // DrawIndexedInstanced before SetPipeline -> fallback cube pipeline
            case 15: return false;
            case 22:
                p += 16;
                break; // SetBlendConstant
            default: return false;
        }
    }
    return false;
}
export function submitCommandStream(streamView) {
    if (!state.gpuDevice || !state.gpuContext || streamView.byteLength === 0)
        return;
    const bytes = copyMemoryViewToScratch(streamView, true);
    if (deferredPresent) {
        latestCommandBytes = bytes.slice();
        return;
    }
    executeCommandBytes(bytes);
}
export function presentLatestFrame() {
    if (!state.gpuDevice || !state.gpuContext || !latestCommandBytes || frameInProgress)
        return;
    releaseFrame();
    executeCommandBytes(latestCommandBytes);
    submitAndPresent();
}
function executeCommandBytes(bytes) {
    if (!state.gpuDevice || !state.gpuContext)
        return;
    const dv = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
    let pos = 0;
    const encoder = state.gpuDevice.createCommandEncoder();
    let pass = null;
    let currentPipeline = null;
    let currentComputePipeline = null;
    let currentPipelineKind = null;
    let currentPipelineHandle = 0;
    let ringOffset = 0;
    let cbHandle = 0;
    let cbOffset = 0;
    let lightingCbHandle = 0;
    let lightingCbOffset = 0;
    let boneHandle = 0;
    let boneOffset = 0;
    let prevBoneHandle = 0;
    let prevBoneOffset = 0;
    let morphHandle = 0;
    let normalHandle = 0;
    let objectDataHandle = 0;
    let localLightsHandle = 0;
    let lightGridHandle = 0;
    let lightIndexListHandle = 0;
    let localShadowDataHandle = 0;
    let lightProfileHandle = 0;
    let skinInfluenceHandle = 0;
    // Slots 0-3 bind base color and lighting; slots 4-10 bind material textures; slots 11-14 bind depth/hair/local-shadow textures.
    const boundTex = new Array(16).fill(0);
    let group0Dirty = true;
    let group1Dirty = true;
    let group2Dirty = true;
    function flushBindGroups() {
        if (!pass || !currentPipeline)
            return;
        if (state.shaderPipelineBindings.has(currentPipelineHandle)) {
            bindShaderPipelineGroups(pass, currentPipelineHandle);
            return;
        }
        if (currentPipelineKind === 'post') {
            if (group0Dirty) {
                const bg0 = getOrCreatePostGroup0BindGroup();
                if (bg0)
                    pass.setBindGroup(0, bg0, [ringOffset]);
                group0Dirty = false;
            }
            if (group1Dirty) {
                const bg1 = getOrCreateTextureBindGroup((boundTex[0] ?? 0), (boundTex[1] ?? 0), (boundTex[2] ?? 0));
                if (bg1)
                    pass.setBindGroup(1, bg1);
                group1Dirty = false;
            }
        }
        else if (currentPipelineKind === 'fullscreen') {
            if (group0Dirty) {
                const bg0 = getOrCreateFullscreenGroup0BindGroup(lightingCbHandle);
                const lOff = lightingCbHandle !== 0 ? lightingCbOffset : 0;
                if (bg0)
                    pass.setBindGroup(0, bg0, [ringOffset, lOff]);
                group0Dirty = false;
            }
            if (group1Dirty) {
                const bg1 = getOrCreateFullscreenGroup1BindGroup((boundTex[0] ?? 0), (boundTex[1] ?? 0), (boundTex[2] ?? 0), (boundTex[3] ?? 0));
                if (bg1)
                    pass.setBindGroup(1, bg1);
                group1Dirty = false;
            }
        }
        else {
            if (group0Dirty) {
                const bg0 = getOrCreateMainGroup0BindGroup(cbHandle, boneHandle, prevBoneHandle, lightingCbHandle, morphHandle, normalHandle, objectDataHandle, skinInfluenceHandle);
                const lOff = lightingCbHandle !== 0 ? lightingCbOffset : 0;
                if (bg0)
                    pass.setBindGroup(0, bg0, [ringOffset, cbOffset, boneOffset, prevBoneOffset, lOff]);
                group0Dirty = false;
            }
            if (group1Dirty) {
                const bg1 = getOrCreateMaterialBindGroup((boundTex[0] ?? 0), (boundTex[4] ?? 0), (boundTex[5] ?? 0), (boundTex[6] ?? 0), (boundTex[7] ?? 0), (boundTex[8] ?? 0), (boundTex[9] ?? 0), (boundTex[10] ?? 0));
                if (bg1)
                    pass.setBindGroup(1, bg1);
                group1Dirty = false;
            }
            if (group2Dirty) {
                const bg2 = getOrCreateLightingGroup2BindGroup((boundTex[1] ?? 0), (boundTex[2] ?? 0), (boundTex[3] ?? 0), (boundTex[11] ?? 0), (boundTex[12] ?? 0), (boundTex[13] ?? 0), localLightsHandle, lightGridHandle, lightIndexListHandle, localShadowDataHandle, (boundTex[14] ?? 0), lightProfileHandle, (boundTex[15] ?? 0));
                if (bg2)
                    pass.setBindGroup(2, bg2);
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
                let usesSwapChain = false;
                for (let i = 0; i < colorCount; i++) {
                    const texHandle = dv.getUint32(pos, true);
                    pos += 4;
                    usesSwapChain ||= texHandle === state.swapChainTextureHandle;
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
                    const view = texHandle === state.swapChainTextureHandle
                        ? state.gpuContext.getCurrentTexture().createView()
                        : state.textureViews.get(texHandle);
                    if (view) {
                        colorAttachments.push({
                            view,
                            clearValue,
                            loadOp: clearFlag !== 0 ? 'clear' : 'load',
                            storeOp: 'store',
                        });
                    }
                }
                const depthHandle = dv.getUint32(pos, true);
                pos += 4;
                let depthStencilAttachment;
                if (depthHandle !== 0) {
                    const depthClear = dv.getUint8(pos++);
                    let depthClearValue = 1.0;
                    let stencilClearValue = 0;
                    if (depthClear !== 0) {
                        depthClearValue = dv.getFloat32(pos, true);
                        pos += 4;
                        stencilClearValue = dv.getUint8(pos++);
                    }
                    const dView = state.textureViews.get(depthHandle);
                    if (dView) {
                        const dFmt = state.textureFormats.get(depthHandle) || '';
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
                }
                else if (state.fallbackDepthTexture && usesSwapChain && !passUsesExplicitPipeline(dv, pos)) {
                    depthStencilAttachment = {
                        view: state.fallbackDepthTexture.createView(),
                        depthClearValue: 1.0,
                        depthLoadOp: 'clear',
                        depthStoreOp: 'store',
                    };
                }
                pass = encoder.beginRenderPass({ colorAttachments, ...(depthStencilAttachment && { depthStencilAttachment }) });
                currentPipeline = null;
                currentPipelineKind = null;
                boundTex.fill(0);
                group0Dirty = true;
                group1Dirty = true;
                group2Dirty = true;
                break;
            }
            case 2: // EndRenderPass
                if (pass) {
                    pass.end();
                    pass = null;
                }
                break;
            case 3: { // SetViewport
                const x = dv.getFloat32(pos, true);
                const y = dv.getFloat32(pos + 4, true);
                const w = dv.getFloat32(pos + 8, true);
                const h = dv.getFloat32(pos + 12, true);
                const minD = dv.getFloat32(pos + 16, true);
                const maxD = dv.getFloat32(pos + 20, true);
                pos += 24;
                if (pass)
                    pass.setViewport(x, y, w, h, minD, maxD);
                break;
            }
            case 4: { // SetScissor
                const l = dv.getInt32(pos, true);
                const t = dv.getInt32(pos + 4, true);
                const r = dv.getInt32(pos + 8, true);
                const b = dv.getInt32(pos + 12, true);
                pos += 16;
                if (pass)
                    pass.setScissorRect(l, t, Math.max(0, r - l), Math.max(0, b - t));
                break;
            }
            case 5: { // SetPipeline
                const handle = dv.getUint32(pos, true);
                pos += 4;
                const p = state.pipelines.get(handle);
                const cp = state.computePipelines.get(handle);
                if (cp) {
                    currentComputePipeline = cp;
                    currentPipelineHandle = handle;
                }
                if (p && pass) {
                    pass.setPipeline(p);
                    currentPipeline = p;
                    currentComputePipeline = null;
                    currentPipelineKind = state.pipelineKinds.get(handle) || 'main';
                    currentPipelineHandle = handle;
                    group0Dirty = true;
                    group1Dirty = true;
                    group2Dirty = true;
                }
                break;
            }
            case 6: { // SetStencilReference
                const refVal = dv.getUint32(pos, true);
                pos += 4;
                if (pass)
                    pass.setStencilReference(refVal);
                break;
            }
            case 7: { // SetRootConstants (dynamic offset in state.rootConstantRingHandle)
                dv.getUint32(pos, true);
                ringOffset = dv.getUint32(pos + 4, true);
                dv.getUint32(pos + 8, true);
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
                }
                else {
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
                }
                else if (slot === 3) {
                    prevBoneHandle = bufHandle;
                    prevBoneOffset = bufOffset;
                }
                else if (slot === 9) {
                    morphHandle = bufHandle;
                }
                else if (slot === 10) {
                    normalHandle = bufHandle;
                }
                else if (slot === 12) {
                    objectDataHandle = bufHandle;
                    group0Dirty = true;
                }
                else if (slot === 13) {
                    localLightsHandle = bufHandle;
                    group2Dirty = true;
                }
                else if (slot === 14) {
                    lightGridHandle = bufHandle;
                    group2Dirty = true;
                }
                else if (slot === 15) {
                    lightIndexListHandle = bufHandle;
                    group2Dirty = true;
                }
                else if (slot === 16) {
                    localShadowDataHandle = bufHandle;
                    group2Dirty = true;
                }
                else if (slot === 17) {
                    skinInfluenceHandle = bufHandle;
                    group0Dirty = true;
                }
                else if (slot === 18) {
                    lightProfileHandle = bufHandle;
                    group2Dirty = true;
                }
                if (slot < 13)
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
                    if ((slot >= 1 && slot <= 3) || (slot >= 11 && slot <= 15))
                        group2Dirty = true;
                }
                break;
            }
            case 12: { // SetVertexBuffer
                const slot = dv.getUint32(pos, true);
                const handle = dv.getUint32(pos + 4, true);
                dv.getUint32(pos + 8, true);
                const offset = dv.getUint32(pos + 12, true);
                pos += 16;
                const buf = state.buffers.get(handle);
                if (pass && buf)
                    pass.setVertexBuffer(slot, buf, offset);
                break;
            }
            case 13: { // SetIndexBuffer
                const handle = dv.getUint32(pos, true);
                const fmtId = dv.getUint8(pos + 4);
                const offset = dv.getUint32(pos + 5, true);
                pos += 9;
                const buf = state.buffers.get(handle);
                if (pass && buf)
                    pass.setIndexBuffer(buf, fmtId === 10 ? 'uint16' : 'uint32', offset);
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
                    if (!currentPipeline && state.fallbackPipeline && state.fallbackBindGroup) {
                        pass.setPipeline(state.fallbackPipeline);
                        pass.setBindGroup(0, state.fallbackBindGroup);
                        if (state.cubeVertexBuf)
                            pass.setVertexBuffer(0, state.cubeVertexBuf);
                        if (state.cubeIndexBuf)
                            pass.setIndexBuffer(state.cubeIndexBuf, 'uint16');
                    }
                    else {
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
            case 18: { // Dispatch
                const x = dv.getUint32(pos, true);
                const y = dv.getUint32(pos + 4, true);
                const z = dv.getUint32(pos + 8, true);
                pos += 12;
                if (pass) {
                    pass.end();
                    pass = null;
                }
                if (currentComputePipeline) {
                    const computePass = encoder.beginComputePass();
                    computePass.setPipeline(currentComputePipeline);
                    bindShaderPipelineGroups(computePass, currentPipelineHandle);
                    computePass.dispatchWorkgroups(x, y, z);
                    computePass.end();
                }
                break;
            }
            case 19: // DispatchIndirect
                pos += 8;
                break;
            case 20: // CopyBuffer
                pos += 32;
                break;
            case 21: { // CopyTexture
                const dstHandle = dv.getUint32(pos, true);
                const srcHandle = dv.getUint32(pos + 4, true);
                pos += 8;
                if (pass) {
                    pass.end();
                    pass = null;
                }
                const dstTex = dstHandle === state.swapChainTextureHandle ? state.gpuContext.getCurrentTexture() : state.textures.get(dstHandle);
                const srcTex = srcHandle === state.swapChainTextureHandle ? state.gpuContext.getCurrentTexture() : state.textures.get(srcHandle);
                const dstSize = dstHandle === state.swapChainTextureHandle ? { width: state.canvasWidth, height: state.canvasHeight } : state.textureSizes.get(dstHandle);
                const srcSize = srcHandle === state.swapChainTextureHandle ? { width: state.canvasWidth, height: state.canvasHeight } : state.textureSizes.get(srcHandle);
                if (dstTex && srcTex && dstSize && srcSize) {
                    const w = Math.min(dstSize.width, srcSize.width);
                    const h = Math.min(dstSize.height, srcSize.height);
                    if (w > 0 && h > 0) {
                        encoder.copyTextureToTexture({ texture: srcTex }, { texture: dstTex }, { width: w, height: h, depthOrArrayLayers: 1 });
                    }
                }
                break;
            }
            case 22: { // SetBlendConstant
                const r = dv.getFloat32(pos, true);
                const g = dv.getFloat32(pos + 4, true);
                const b = dv.getFloat32(pos + 8, true);
                const a = dv.getFloat32(pos + 12, true);
                pos += 16;
                if (pass)
                    pass.setBlendConstant({ r, g, b, a });
                break;
            }
            case 24: { // SetShaderBuffer
                const group = dv.getUint32(pos, true);
                const binding = dv.getUint32(pos + 4, true);
                const kind = dv.getUint8(pos + 8);
                const handle = dv.getUint32(pos + 9, true);
                const offset = Number(dv.getBigUint64(pos + 13, true));
                pos += 21;
                shaderResources.set(`${group}:${binding}`, { kind: 'buffer', resourceKind: kind, handle, offset });
                break;
            }
            case 25: { // SetShaderTexture
                const group = dv.getUint32(pos, true);
                const binding = dv.getUint32(pos + 4, true);
                const handle = dv.getUint32(pos + 8, true);
                const writable = dv.getUint8(pos + 12) !== 0;
                pos += 13;
                const resourceKind = state.textureFormats.get(handle)?.startsWith('depth') ? 4 : writable ? 7 : 3;
                shaderResources.set(`${group}:${binding}`, { kind: 'texture', resourceKind, handle, writable });
                break;
            }
            case 26: { // SetShaderSampler
                const group = dv.getUint32(pos, true);
                const binding = dv.getUint32(pos + 4, true);
                const samplerType = dv.getUint8(pos + 8);
                pos += 9;
                shaderResources.set(`${group}:${binding}`, {
                    kind: 'sampler',
                    resourceKind: samplerType === 3 ? 6 : 5,
                    samplerType,
                });
                break;
            }
            case 23: { // CopyTextureRegion
                const dstHandle = dv.getUint32(pos, true);
                const dstX = dv.getUint32(pos + 4, true);
                const dstY = dv.getUint32(pos + 8, true);
                const srcHandle = dv.getUint32(pos + 12, true);
                const srcX = dv.getUint32(pos + 16, true);
                const srcY = dv.getUint32(pos + 20, true);
                const width = dv.getUint32(pos + 24, true);
                const height = dv.getUint32(pos + 28, true);
                pos += 32;
                if (pass) {
                    pass.end();
                    pass = null;
                }
                const dstTex = dstHandle === state.swapChainTextureHandle ? state.gpuContext.getCurrentTexture() : state.textures.get(dstHandle);
                const srcTex = srcHandle === state.swapChainTextureHandle ? state.gpuContext.getCurrentTexture() : state.textures.get(srcHandle);
                if (dstTex && srcTex && width > 0 && height > 0) {
                    encoder.copyTextureToTexture({ texture: srcTex, origin: { x: srcX, y: srcY, z: 0 } }, { texture: dstTex, origin: { x: dstX, y: dstY, z: 0 } }, { width, height, depthOrArrayLayers: 1 });
                }
                break;
            }
            default:
                pos = dv.byteLength;
                break;
        }
    }
    if (pass)
        pass.end();
    state.pendingEncoders.push(encoder.finish());
}
export function submitAndPresent() {
    frameInProgress = false;
    try {
        if (state.gpuDevice && state.pendingEncoders.length)
            state.gpuDevice.queue.submit(state.pendingEncoders);
    } finally {
        releaseFrame();
    }
}
