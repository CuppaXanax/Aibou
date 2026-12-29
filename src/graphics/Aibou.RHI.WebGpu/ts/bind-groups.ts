import { state } from './state.js';

function requireResource<T>(resource: T | null | undefined): T {
    if (!resource) throw new Error('WebGPU resource requested before initialization.');
    return resource;
}

export function getOrCreateMainGroup0BindGroup(cbHandle: number, boneHandle: number, prevBoneHandle: number, lightingCbHandle: number, morphHandle: number, normalHandle: number, objectDataHandle: number, skinInfluenceHandle: number) {
    const lcbKey = lightingCbHandle || 0;
    const cacheKey = lcbKey + ',' + morphHandle + ',' + normalHandle + ',' + objectDataHandle + ',' + skinInfluenceHandle;
    let m1 = state.mainGroup0BindGroups.get(cbHandle);
    if (!m1) { m1 = new Map(); state.mainGroup0BindGroups.set(cbHandle, m1); }
    let m2 = m1.get(boneHandle);
    if (!m2) { m2 = new Map(); m1.set(boneHandle, m2); }
    let m3 = m2.get(prevBoneHandle);
    if (!m3) { m3 = new Map(); m2.set(prevBoneHandle, m3); }
    let bg = m3.get(cacheKey);
    if (bg) return bg;

    const ringBuf = state.buffers.get(state.rootConstantRingHandle);
    const cbBuf = state.buffers.get(cbHandle);
    const boneBuf = state.buffers.get(boneHandle);
    const prevBoneBuf = state.buffers.get(prevBoneHandle);
    const lightBuf = lcbKey !== 0 ? state.buffers.get(lcbKey) : state.defaultLightingCbBuffer;
    const morphBuf = state.buffers.get(morphHandle) || state.defaultMorphBuffer;
    const normalBuf = state.buffers.get(normalHandle) || state.defaultMorphBuffer;
    const objectDataBuf = state.buffers.get(objectDataHandle) || state.defaultObjectDataBuffer;
    const skinInfluenceBuf = state.buffers.get(skinInfluenceHandle) || state.defaultMorphBuffer;
    if (!ringBuf || !cbBuf || !boneBuf || !prevBoneBuf || !lightBuf || !morphBuf || !normalBuf || !objectDataBuf || !skinInfluenceBuf || !state.gpuDevice || !state.mainGroup0Layout) return null;

    const ringSize = Math.min(state.bufferSizes.get(state.rootConstantRingHandle) || 256, 256);
    const cbSize = Math.min(state.bufferSizes.get(cbHandle) || 512, 512);
    const boneSize = Math.min(state.bufferSizes.get(boneHandle) || 32768, 32768);
    const prevBoneSize = Math.min(state.bufferSizes.get(prevBoneHandle) || 32768, 32768);
    const lightSize = lcbKey !== 0 ? Math.min(state.bufferSizes.get(lcbKey) || 2048, 2048) : 2048;

    bg = state.gpuDevice.createBindGroup({
        layout: state.mainGroup0Layout,
        entries: [
            { binding: 0, resource: { buffer: ringBuf, offset: 0, size: ringSize } },
            { binding: 1, resource: { buffer: cbBuf, offset: 0, size: cbSize } },
            { binding: 2, resource: { buffer: boneBuf, offset: 0, size: boneSize } },
            { binding: 3, resource: { buffer: prevBoneBuf, offset: 0, size: prevBoneSize } },
            { binding: 4, resource: { buffer: lightBuf, offset: 0, size: lightSize } },
            { binding: 5, resource: { buffer: morphBuf } },
            { binding: 6, resource: { buffer: normalBuf } },
            { binding: 7, resource: { buffer: objectDataBuf } },
            { binding: 8, resource: { buffer: skinInfluenceBuf } },
        ],
    });
    m3.set(cacheKey, bg);
    return bg;
}

export function getOrCreateLightingGroup2BindGroup(
    shadowHandle: number,
    iblHandle: number,
    giHandle: number,
    depthHandle: number,
    hairHandle: number,
    noHairHandle: number,
    localLightsHandle: number = 0,
    lightGridHandle: number = 0,
    lightIndexListHandle: number = 0,
    localShadowDataHandle: number = 0,
    localShadowAtlasHandle: number = 0,
    lightProfileHandle: number = 0,
    bakedLightmapHandle: number = 0,
) {
    const sKey = shadowHandle || 0;
    const iKey = iblHandle || 0;
    const gKey = giHandle || 0;
    const dKey = depthHandle || 0;
    const hKey = hairHandle || 0;
    const nKey = noHairHandle || 0;
    const llKey = localLightsHandle || 0;
    const lgKey = lightGridHandle || 0;
    const liKey = lightIndexListHandle || 0;
    const lsKey = localShadowDataHandle || 0;
    const laKey = localShadowAtlasHandle || 0;
    const lpKey = lightProfileHandle || 0;
    const blKey = bakedLightmapHandle || 0;
    const cacheKey = `${sKey},${iKey},${gKey},${dKey},${hKey},${nKey},${llKey},${lgKey},${liKey},${lsKey},${laKey},${lpKey},${blKey}`;
    let bg = state.lightingGroup2BindGroups.get(cacheKey);
    if (bg) return bg;

    if (!state.gpuDevice || !state.lightingGroup2Layout) return null;
    const shadowView = (sKey !== 0 && state.textureViews.get(sKey)) || state.defaultDepthView;
    const iblView = (iKey !== 0 && state.textureViews.get(iKey)) || state.defaultZeroRgba16fView;
    const giView = (gKey !== 0 && state.textureViews.get(gKey)) || state.defaultZeroRgba16fView;
    // Bind (2,5) even without a depth prepass; the cleared 1x1 float view satisfies the unfilterable-float layout.
    const depthView = (dKey !== 0 && state.textureViews.get(dKey)) || state.defaultZeroRgba16fView;
    const hairView = (hKey !== 0 && state.textureViews.get(hKey)) || state.defaultZeroRgba16fView;
    const noHairView = (nKey !== 0 && state.textureViews.get(nKey)) || state.defaultZeroRgba16fView;
    const localLightsBuf = (llKey !== 0 && state.buffers.get(llKey)) || state.defaultClusterStorageBuffer;
    const lightGridBuf = (lgKey !== 0 && state.buffers.get(lgKey)) || state.defaultClusterStorageBuffer;
    const lightIndexListBuf = (liKey !== 0 && state.buffers.get(liKey)) || state.defaultClusterStorageBuffer;
    const localShadowDataBuf = (lsKey !== 0 && state.buffers.get(lsKey)) || state.defaultClusterStorageBuffer;
    const localShadowAtlasView = (laKey !== 0 && state.textureViews.get(laKey)) || state.defaultDepthView;
    const lightProfileBuf = (lpKey !== 0 && state.buffers.get(lpKey)) || state.defaultClusterStorageBuffer;
    const bakedLightmapView = (blKey !== 0 && state.textureViews.get(blKey)) || state.defaultZeroRgba16fView;

    bg = state.gpuDevice.createBindGroup({
        layout: state.lightingGroup2Layout,
        entries: [
            { binding: 0, resource: requireResource(shadowView) },
            { binding: 1, resource: requireResource(state.pointClampSampler) },
            { binding: 2, resource: requireResource(iblView) },
            { binding: 3, resource: requireResource(state.linearClampSampler) },
            { binding: 4, resource: requireResource(giView) },
            { binding: 5, resource: requireResource(depthView) },
            { binding: 6, resource: requireResource(hairView) },
            { binding: 7, resource: requireResource(noHairView) },
            { binding: 8, resource: { buffer: requireResource(localLightsBuf) } },
            { binding: 9, resource: { buffer: requireResource(lightGridBuf) } },
            { binding: 10, resource: { buffer: requireResource(lightIndexListBuf) } },
            { binding: 11, resource: { buffer: requireResource(localShadowDataBuf) } },
            { binding: 12, resource: requireResource(localShadowAtlasView) },
            { binding: 13, resource: { buffer: requireResource(lightProfileBuf) } },
            { binding: 14, resource: { buffer: requireResource(state.defaultClusterStorageBuffer) } },
            { binding: 15, resource: requireResource(bakedLightmapView) },
        ],
    });
    state.lightingGroup2BindGroups.set(cacheKey, bg);
    return bg;
}

export function getOrCreateFullscreenGroup0BindGroup(lightingCbHandle: number) {
    const lcbKey = lightingCbHandle || 0;
    let bg = state.fullscreenGroup0BindGroups.get(lcbKey);
    if (bg) return bg;

    const ringBuf = state.buffers.get(state.rootConstantRingHandle);
    const lightBuf = lcbKey !== 0 ? state.buffers.get(lcbKey) : state.defaultLightingCbBuffer;
    if (!ringBuf || !lightBuf || !state.gpuDevice || !state.fullscreenGroup0Layout) return null;

    const ringSize = Math.min(state.bufferSizes.get(state.rootConstantRingHandle) || 256, 256);
    const lightSize = lcbKey !== 0 ? Math.min(state.bufferSizes.get(lcbKey) || 2048, 2048) : 2048;

    bg = state.gpuDevice.createBindGroup({
        layout: state.fullscreenGroup0Layout,
        entries: [
            { binding: 0, resource: { buffer: ringBuf, offset: 0, size: ringSize } },
            { binding: 1, resource: { buffer: lightBuf, offset: 0, size: lightSize } },
        ],
    });
    state.fullscreenGroup0BindGroups.set(lcbKey, bg);
    return bg;
}

export function getOrCreateFullscreenGroup1BindGroup(t0: number, t1: number, t2: number, t3: number) {
    const k0 = t0 || 0;
    const k1 = t1 || 0;
    const k2 = t2 || 0;
    const k3 = t3 || 0;
    let m1 = state.fullscreenGroup1BindGroups.get(k0);
    if (!m1) { m1 = new Map(); state.fullscreenGroup1BindGroups.set(k0, m1); }
    let m2 = m1.get(k1);
    if (!m2) { m2 = new Map(); m1.set(k1, m2); }
    let m3 = m2.get(k2);
    if (!m3) { m3 = new Map(); m2.set(k2, m3); }
    let bg = m3.get(k3);
    if (bg) return bg;

    if (!state.gpuDevice || !state.fullscreenGroup1Layout) return null;
    const v0 = (k0 !== 0 && state.textureViews.get(k0)) || state.defaultZeroRgba16fView;
    const v1 = (k1 !== 0 && state.textureViews.get(k1)) || state.defaultZeroRgba16fView;
    const v2 = (k2 !== 0 && state.textureViews.get(k2)) || state.defaultZeroRgba16fView;
    const v3 = (k3 !== 0 && state.textureViews.get(k3)) || state.defaultZeroRgba16fView;

    bg = state.gpuDevice.createBindGroup({
        layout: state.fullscreenGroup1Layout,
        entries: [
            { binding: 0, resource: requireResource(v0) },
            { binding: 1, resource: requireResource(v1) },
            { binding: 2, resource: requireResource(v2) },
            { binding: 3, resource: requireResource(v3) },
            { binding: 4, resource: requireResource(state.pointClampSampler) },
            { binding: 5, resource: requireResource(state.linearClampSampler) },
            { binding: 6, resource: { buffer: requireResource(state.defaultClusterStorageBuffer) } },
        ],
    });
    m3.set(k3, bg);
    return bg;
}

export function getOrCreatePostGroup0BindGroup() {
    if (state.postGroup0BindGroup) return state.postGroup0BindGroup;
    const ringBuf = state.buffers.get(state.rootConstantRingHandle);
    if (!ringBuf || !state.gpuDevice || !state.postGroup0Layout) return null;
    const ringSize = Math.min(state.bufferSizes.get(state.rootConstantRingHandle) || 256, 256);
    state.postGroup0BindGroup = state.gpuDevice.createBindGroup({
        layout: state.postGroup0Layout,
        entries: [
            { binding: 0, resource: { buffer: ringBuf, offset: 0, size: ringSize } },
        ],
    });
    return state.postGroup0BindGroup;
}

export function getOrCreateTextureBindGroup(texHandle: number, secondaryHandle: number = 0, paletteHandle: number = 0) {
    if (!texHandle) return state.defaultWhiteTextureBindGroup;
    const key = `${texHandle},${secondaryHandle},${paletteHandle}`;
    let bg = state.textureBindGroups.get(key);
    if (bg) return bg;
    const view = state.textureViews.get(texHandle);
    const secondaryFormat = state.textureFormats.get(secondaryHandle) || '';
    const paletteFormat = state.textureFormats.get(paletteHandle) || '';
    const secondaryView = secondaryHandle && secondaryFormat !== 'r8uint' &&
        !secondaryFormat.startsWith('depth') && state.textureViews.get(secondaryHandle);
    const paletteView = paletteHandle && paletteFormat !== 'r8uint' &&
        !paletteFormat.startsWith('depth') && state.textureViews.get(paletteHandle);
    if (!view || !state.gpuDevice || !state.textureBindGroupLayout) return state.defaultWhiteTextureBindGroup;
    bg = state.gpuDevice.createBindGroup({
        layout: state.textureBindGroupLayout,
        entries: [
            { binding: 0, resource: state.textureFormats.get(texHandle) === 'r8uint' ? requireResource(state.defaultWhiteTexture).createView() : view },
            { binding: 1, resource: requireResource(state.linearClampSampler) },
            { binding: 2, resource: requireResource(state.pointClampSampler) },
            { binding: 3, resource: requireResource(state.linearWrapSampler) },
            { binding: 4, resource: requireResource(state.pointWrapSampler) },
            { binding: 5, resource: requireResource(state.linearMirrorSampler) },
            { binding: 6, resource: requireResource(state.pointMirrorSampler) },
            { binding: 7, resource: requireResource(secondaryView || state.defaultZeroRgba16fView) },
            { binding: 8, resource: requireResource(paletteView || requireResource(state.defaultWhiteTexture).createView()) },
            { binding: 9, resource: state.textureFormats.get(texHandle) === 'r8uint' ? view : requireResource(state.defaultIntegerTexture).createView() },
            { binding: 10, resource: requireResource(state.defaultZeroRgba16fView) },
        ],
    });
    state.textureBindGroups.set(key, bg);
    return bg;
}

export function materialTextureView(texHandle: number) {
    if (texHandle) {
        const view = state.textureViews.get(texHandle);
        if (view) return view;
    }
    if (!state.defaultWhiteView) state.defaultWhiteView = requireResource(state.defaultWhiteTexture).createView();
    return state.defaultWhiteView;
}

export function getOrCreateMaterialBindGroup(baseHandle: number, normalHandle: number, metalRoughHandle: number, emissiveHandle: number, rampHandle: number, ilmHandle: number, sdfFaceHandle: number, custom0Handle: number) {
    if (!state.gpuDevice || !state.materialBindGroupLayout) return null;
    const key = [baseHandle, normalHandle, metalRoughHandle, emissiveHandle, rampHandle, ilmHandle, sdfFaceHandle, custom0Handle].join(',');
    let bg = state.materialBindGroups.get(key);
    if (bg) return bg;
    bg = state.gpuDevice.createBindGroup({
        layout: state.materialBindGroupLayout,
        entries: [
            { binding: 0, resource: materialTextureView(baseHandle) },
            { binding: 1, resource: requireResource(state.linearSampler) },
            { binding: 2, resource: materialTextureView(normalHandle) },
            { binding: 3, resource: materialTextureView(metalRoughHandle) },
            { binding: 4, resource: materialTextureView(emissiveHandle) },
            { binding: 5, resource: materialTextureView(rampHandle) },
            { binding: 6, resource: materialTextureView(ilmHandle) },
            { binding: 7, resource: materialTextureView(sdfFaceHandle) },
            { binding: 8, resource: materialTextureView(custom0Handle) },
            { binding: 9, resource: requireResource(state.linearMirrorSampler) },
            { binding: 10, resource: requireResource(state.pointMirrorSampler) },
            { binding: 11, resource: requireResource(state.pointWrapSampler) },
            { binding: 12, resource: requireResource(state.pointClampSampler) },
        ],
    });
    state.materialBindGroups.set(key, bg);
    return bg;
}

