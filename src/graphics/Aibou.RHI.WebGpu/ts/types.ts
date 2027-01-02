/** The .NET JSInterop Span<byte> view is valid only for the duration of a call. */
export interface MemoryView {
    readonly byteLength: number;
    copyTo(destination: Uint8Array<ArrayBuffer>): void;
}

export type PipelineKind = 'main' | 'post' | 'fullscreen';

export type BufferHandle = number;
export type TextureHandle = number;
export type PipelineHandle = number;

export interface TextureSize {
    width: number;
    height: number;
}

/** Serialized .NET binding manifest entry (sixteen bytes on the wire). */
export interface BindingManifestEntry {
    group: number;
    binding: number;
    kind: number;
    sampleType: number;
    visibility: number;
    hasDynamicOffset: boolean;
    samplerType: number;
    byteSize: number;
    storageFormat: number;
    storageReadWrite: boolean;
}

export type CommandOpcode = 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 | 9 | 10 | 11 | 12 | 13
    | 14 | 15 | 16 | 17 | 18 | 19 | 20 | 21 | 22 | 23 | 24 | 25 | 26;

export interface ShaderPipelineBindings {
    readonly groupLayouts: readonly GPUBindGroupLayout[];
    readonly entriesByGroup: readonly (readonly BindingManifestEntry[])[];
}

export interface WebGpuState {
    gpuAdapter: GPUAdapter | null;
    gpuDevice: GPUDevice | null;
    supportsTextureCompressionBc: boolean;
    gpuContext: GPUCanvasContext | null;
    canvasFormat: GPUTextureFormat;
    fallbackDepthTexture: GPUTexture | null;
    canvasWidth: number;
    canvasHeight: number;
    linearSampler: GPUSampler | null;
    pointClampSampler: GPUSampler | null;
    linearClampSampler: GPUSampler | null;
    linearWrapSampler: GPUSampler | null;
    pointWrapSampler: GPUSampler | null;
    linearMirrorSampler: GPUSampler | null;
    pointMirrorSampler: GPUSampler | null;
    mainGroup0Layout: GPUBindGroupLayout | null;
    postGroup0Layout: GPUBindGroupLayout | null;
    textureBindGroupLayout: GPUBindGroupLayout | null;
    materialBindGroupLayout: GPUBindGroupLayout | null;
    lightingGroup2Layout: GPUBindGroupLayout | null;
    fullscreenGroup0Layout: GPUBindGroupLayout | null;
    fullscreenGroup1Layout: GPUBindGroupLayout | null;
    mainPipelineLayout: GPUPipelineLayout | null;
    postPipelineLayout: GPUPipelineLayout | null;
    fullscreenPipelineLayout: GPUPipelineLayout | null;
    postGroup0BindGroup: GPUBindGroup | null;
    defaultWhiteTexture: GPUTexture | null;
    defaultWhiteTextureBindGroup: GPUBindGroup | null;
    defaultIntegerTexture: GPUTexture | null;
    defaultWhiteView: GPUTextureView | null;
    defaultDepthTexture: GPUTexture | null;
    defaultDepthView: GPUTextureView | null;
    defaultZeroRgba16fTexture: GPUTexture | null;
    defaultZeroRgba16fView: GPUTextureView | null;
    defaultLightingCbBuffer: GPUBuffer | null;
    defaultMorphBuffer: GPUBuffer | null;
    defaultObjectDataBuffer: GPUBuffer | null;
    defaultClusterStorageBuffer: GPUBuffer | null;
    swapChainTextureHandle: number;
    rootConstantRingHandle: number;
    uploadScratch: Uint8Array<ArrayBuffer>;
    streamScratch: Uint8Array<ArrayBuffer>;
    fallbackCameraBufHandle: number;
    fallbackInstanceBufHandle: number;
    cubeVertexBuf: GPUBuffer | null;
    cubeIndexBuf: GPUBuffer | null;
    fallbackPipeline: GPURenderPipeline | null;
    fallbackBindGroup: GPUBindGroup | null;
    fallbackBindGroupLayout: GPUBindGroupLayout | null;
    pendingEncoders: GPUCommandBuffer[];
    pendingTextureDestruction: GPUTexture[];
    buffers: Map<BufferHandle, GPUBuffer>;
    bufferSizes: Map<BufferHandle, number>;
    textures: Map<TextureHandle, GPUTexture>;
    textureViews: Map<TextureHandle, GPUTextureView>;
    textureFormats: Map<TextureHandle, GPUTextureFormat>;
    textureSizes: Map<TextureHandle, TextureSize>;
    textureBindGroups: Map<string, GPUBindGroup>;
    materialBindGroups: Map<string, GPUBindGroup>;
    mainGroup0BindGroups: Map<number, Map<number, Map<number, Map<string, GPUBindGroup>>>>;
    lightingGroup2BindGroups: Map<string, GPUBindGroup>;
    fullscreenGroup0BindGroups: Map<number, GPUBindGroup>;
    fullscreenGroup1BindGroups: Map<number, Map<number, Map<number, Map<number, GPUBindGroup>>>>;
    pipelines: Map<PipelineHandle, GPURenderPipeline>;
    pipelineKinds: Map<PipelineHandle, PipelineKind>;
    computePipelines: Map<PipelineHandle, GPUComputePipeline>;
    shaderPipelineBindings: Map<PipelineHandle, ShaderPipelineBindings>;
    shaderBindGroups: Map<string, GPUBindGroup>;
    dynamicBindGroupLayouts: Map<string, GPUBindGroupLayout>;
    dynamicPipelineLayouts: Map<string, GPUPipelineLayout>;
}
