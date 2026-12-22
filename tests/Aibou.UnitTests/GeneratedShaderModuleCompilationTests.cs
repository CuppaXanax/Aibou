using System.Text;
using Aibou.Core.Hosting;
using Aibou.Rendering;
using Aibou.Rhi;
using Aibou.Rhi.WebGpu;
using Aibou.Shaders;
using Xunit;

namespace Aibou.UnitTests;

public sealed class GeneratedShaderModuleCompilationTests
{
    [Fact]
    public void CreateCompileRequest_SelectsTargetArtifactAndPreservesModuleIdentity()
    {
        GeneratedShaderModule module = CreateModule();

        ShaderCompileRequest hlsl = module.CreateShaderCompileRequest(RhiShaderTarget.Hlsl6_6, "Main");
        ShaderCompileRequest wgsl = module.CreateShaderCompileRequest(RhiShaderTarget.Wgsl, "Main", "CustomModule");

        Assert.Equal("GeneratedModule", hlsl.Name);
        Assert.Equal("CustomModule", wgsl.Name);
        Assert.Equal("hlsl source", hlsl.Source);
        Assert.Equal("wgsl source", wgsl.Source);
        Assert.Equal(ShaderStage.Vertex, hlsl.Stage);
        Assert.Equal("6_0", hlsl.TargetProfile);
        Assert.Equal("wgsl", wgsl.TargetProfile);
    }

    [Fact]
    public void CreateCompileRequest_UsesStableProfileAcrossDeviceShaderModels()
    {
        GeneratedShaderModule module = CreateModule();
        RhiShaderTarget shaderModel66 = new(RhiShaderLanguage.Hlsl, "6_6");
        RhiShaderTarget shaderModel67 = new(RhiShaderLanguage.Hlsl, "6_7");
        ShaderCompileRequest request66 = module.CreateShaderCompileRequest(shaderModel66, "Main");
        ShaderCompileRequest request67 = module.CreateShaderCompileRequest(shaderModel67, "Main");
        ShaderVariantArchive archive = ShaderVariantArchive.Capture("dxil", new SourceEchoCompiler());

        _ = archive.Compile(request66);
        ShaderCompileResult fromNewerTarget = archive.Compile(request67);

        Assert.Equal("6_0", request66.TargetProfile);
        Assert.Equal(request66, request67);
        Assert.True(fromNewerTarget.FromCache);
        Assert.Single(archive.VariantIdentities);
        Assert.Equal("6_6", CreateModule(
            ShaderFeature.Int64,
            new GeneratedShaderEntry("Main", ShaderStageKind.Compute))
            .CreateShaderCompileRequest(shaderModel67, "Main").TargetProfile);
        Assert.Equal("6_5", CreateModule(
            ShaderFeature.MeshShaders,
            new GeneratedShaderEntry("Main", ShaderStageKind.Vertex))
            .CreateShaderCompileRequest(shaderModel67, "Main").TargetProfile);
        Assert.Equal("6_6", CreateModule(
            ShaderFeature.BindlessResources,
            new GeneratedShaderEntry("Main", ShaderStageKind.Vertex))
            .CreateShaderCompileRequest(shaderModel67, "Main").TargetProfile);
    }

    [Fact]
    public void CreateCompileRequest_ValidatesEntryAndArtifactAvailability()
    {
        GeneratedShaderModule module = CreateModule();

        Assert.Throws<ArgumentException>(() =>
            module.CreateShaderCompileRequest(RhiShaderTarget.Wgsl, "Missing"));
        Assert.Throws<NotSupportedException>(() =>
            CreateWgslOnlyModule().CreateShaderCompileRequest(RhiShaderTarget.Hlsl6_6, "Main"));
    }

    [Fact]
    public void CreateCompileRequest_RejectsUnsupportedStageAndDeviceFeatures()
    {
        GeneratedShaderModule meshModule = CreateModule(
            new GeneratedShaderEntry("MeshMain", ShaderStageKind.Mesh, RequiredFeatures: ShaderFeature.MeshShaders));
        Assert.Throws<NotSupportedException>(() =>
            meshModule.CreateShaderCompileRequest(RhiShaderTarget.Wgsl, "MeshMain"));
        Assert.Throws<NotSupportedException>(() =>
            meshModule.CreateShaderCompileRequest(new RhiShaderTarget(RhiShaderLanguage.Hlsl, "6_4"), "MeshMain"));

        GeneratedShaderModule rayTracingModule = CreateModule(
            new GeneratedShaderEntry("RayMain", ShaderStageKind.Vertex, RequiredFeatures: ShaderFeature.RayTracing));
        GeneratedShaderModule moduleRequirement = CreateModule(
            ShaderFeature.RayTracing,
            new GeneratedShaderEntry("Main", ShaderStageKind.Vertex));
        RhiDeviceCapabilities noOptionalFeatures = new(
            "Test device",
            DedicatedVideoMemoryBytes: 0,
            IsSoftwareAdapter: true,
            ShaderModelMajor: 6,
            ShaderModelMinor: 6,
            BindlessTier: 0,
            MeshShaderTier: 0,
            RayTracingTier: 0,
            SupportsIndirectDraw: false,
            SupportsWaveOps: false)
        {
            ShaderTarget = RhiShaderTarget.Hlsl6_6
        };
        using IRhiDevice device = CreateCapabilityTestDevice(RhiShaderTarget.Hlsl6_6, noOptionalFeatures);
        GeneratedShaderModule waveModule = CreateModule(
            new GeneratedShaderEntry("WaveMain", ShaderStageKind.Compute, RequiredFeatures: ShaderFeature.WaveOperations));
        Assert.Throws<NotSupportedException>(() =>
            rayTracingModule.CreateShaderCompileRequest(device, "RayMain"));
        Assert.Throws<NotSupportedException>(() =>
            moduleRequirement.CreateShaderCompileRequest(device, "Main"));
        Assert.Throws<NotSupportedException>(() =>
            waveModule.CreateShaderCompileRequest(device, "WaveMain"));
        Assert.Throws<NotSupportedException>(() =>
            meshModule.CreateShaderCompileRequest(device, "MeshMain"));
    }

    [Fact]
    public void CompileShader_ResolvesCompilerFromServicesAndPreservesArchiveIdentity()
    {
        using WebGpuRhiDevice device = CreateDevice();
        GeneratedShaderModule module = CreateModule();
        ShaderVariantArchive archive = ShaderVariantArchive.Capture("wgsl", new SourceEchoCompiler());
        var services = new TestServiceProvider(archive);

        ShaderCompileResult first = module.CompileShader(device, services, "Main");
        ShaderCompileResult second = module.CompileShader(device, services, "Main");

        Assert.True(second.FromCache);
        Assert.Equal(first.PermutationKey, second.PermutationKey);
        string identity = Assert.Single(archive.VariantIdentities);
        Assert.StartsWith("source:GeneratedModule:", identity);

        byte[] packagedBytes = archive.ToArray();
        ShaderVariantArchive packaged = ShaderVariantArchive.Open("wgsl", packagedBytes);
        ShaderCompileRequest sameRequest = module.CreateShaderCompileRequest(device, "Main");
        Assert.Equal(first.Bytecode, packaged.Compile(sameRequest).Bytecode);
    }

    private static GeneratedShaderModule CreateModule(params GeneratedShaderEntry[] entries) =>
        new(
            "GeneratedModule",
            [
                new GeneratedShaderArtifact(ShaderLanguage.Hlsl, "hlsl source", "GeneratedModule.hlsl"),
                new GeneratedShaderArtifact(ShaderLanguage.Wgsl, "wgsl source", "GeneratedModule.wgsl")
            ],
            entries.Length == 0 ? [new GeneratedShaderEntry("Main", ShaderStageKind.Vertex)] : entries);

    private static GeneratedShaderModule CreateModule(
        ShaderFeature requiredFeatures,
        params GeneratedShaderEntry[] entries) =>
        new(
            "GeneratedModule",
            [
                new GeneratedShaderArtifact(ShaderLanguage.Hlsl, "hlsl source", "GeneratedModule.hlsl"),
                new GeneratedShaderArtifact(ShaderLanguage.Wgsl, "wgsl source", "GeneratedModule.wgsl")
            ],
            entries,
            requiredFeatures);

    private static GeneratedShaderModule CreateWgslOnlyModule() =>
        new(
            "WgslOnly",
            [new GeneratedShaderArtifact(ShaderLanguage.Wgsl, "wgsl source", "WgslOnly.wgsl")],
            [new GeneratedShaderEntry("Main", ShaderStageKind.Vertex)]);

    private static WebGpuRhiDevice CreateDevice() =>
        new(new WebGpuRhiOptions { Bridge = new NullWebGpuBridge() });

    private static IRhiDevice CreateCapabilityTestDevice(RhiShaderTarget target, RhiDeviceCapabilities capabilities)
    {
        return new CapabilityTestDevice(capabilities with { ShaderTarget = target });
    }

    private sealed class SourceEchoCompiler : IShaderCompiler
    {
        public ShaderCompileResult Compile(ShaderCompileRequest request) =>
            new(Encoding.UTF8.GetBytes(request.Source), request.Name, FromCache: false);
    }

    private sealed class TestServiceProvider(IShaderCompiler compiler) : IAibouServiceProvider
    {
        public T GetRequiredService<T>() where T : class =>
            GetService<T>() ?? throw new InvalidOperationException($"Service '{typeof(T)}' is not registered.");

        public T? GetService<T>() where T : class =>
            compiler is T service ? service : null;

        public IReadOnlyList<T> GetServices<T>() where T : class =>
            GetService<T>() is { } service ? [service] : [];
    }

    private sealed class CapabilityTestDevice(RhiDeviceCapabilities capabilities) : IRhiDevice
    {
        public string BackendName => "Test device";
        public RhiDeviceCapabilities Capabilities => capabilities;
        public RhiShaderTarget ShaderTarget => capabilities.ShaderTarget;
        public ulong CurrentFrameIndex => 0;
        public int FrameLatency => 1;
        public bool HasSwapChain => false;
        public RhiFormat BackBufferFormat => throw new NotSupportedException();
        public double LastGpuFrameTimeMs => 0;
        public double LastFrameFenceWaitMs => 0;
        public ulong LastFrameUploadBytes => 0;
        public int PendingDeferredReleases => 0;

        public RhiBufferHandle CreateBuffer(in RhiBufferDesc desc) => throw new NotSupportedException();
        public void DestroyBuffer(RhiBufferHandle handle) => throw new NotSupportedException();
        public void UploadBufferData<T>(RhiBufferHandle handle, ReadOnlySpan<T> data, ulong dstOffsetBytes = 0)
            where T : unmanaged => throw new NotSupportedException();
        public RhiTextureHandle CreateTexture(in RhiTextureDesc desc) => throw new NotSupportedException();
        public void DestroyTexture(RhiTextureHandle handle) => throw new NotSupportedException();
        public void UploadTexture2D(RhiTextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height) =>
            throw new NotSupportedException();
        public void UploadTextureRegion2D(
            RhiTextureHandle handle,
            ReadOnlySpan<byte> rgbaPixels,
            uint x,
            uint y,
            uint width,
            uint height,
            uint sourceRowStrideBytes = 0) => throw new NotSupportedException();
        public void UploadTextureMip(
            RhiTextureHandle handle,
            ReadOnlySpan<byte> rgbaPixels,
            uint width,
            uint height,
            uint mipLevel) => throw new NotSupportedException();
        public void UploadCompressedTextureMip(
            RhiTextureHandle handle,
            ReadOnlySpan<byte> blocks,
            uint width,
            uint height,
            uint mipLevel) => throw new NotSupportedException();
        public RhiPipelineHandle CreateGraphicsPipeline(RhiGraphicsPipelineDesc desc) => throw new NotSupportedException();
        public RhiPipelineHandle CreateComputePipeline(RhiComputePipelineDesc desc) => throw new NotSupportedException();
        public RhiPipelineHandle CreateMeshPipeline(RhiMeshPipelineDesc desc) => throw new NotSupportedException();
        public void DestroyPipeline(RhiPipelineHandle handle) => throw new NotSupportedException();
        public BindlessDescriptorIndex GetBindlessIndex(RhiBufferHandle handle) => throw new NotSupportedException();
        public BindlessDescriptorIndex GetBindlessIndex(RhiTextureHandle handle) => throw new NotSupportedException();
        public BindlessDescriptorIndex GetBindlessUavIndex(RhiTextureHandle handle) => throw new NotSupportedException();
        public void BeginFrame() => throw new NotSupportedException();
        public IRhiCommandList AcquireCommandList(RhiQueueType queueType = RhiQueueType.Graphics) =>
            throw new NotSupportedException();
        public void Submit(IRhiCommandList commandList) => throw new NotSupportedException();
        public void EndFrame() => throw new NotSupportedException();
        public void WaitIdle() => throw new NotSupportedException();
        public void ConfigureSwapChain(nint windowHandle, uint width, uint height) => throw new NotSupportedException();
        public void ResizeSwapChain(uint width, uint height) => throw new NotSupportedException();
        public RhiTextureHandle GetBackBufferTexture() => throw new NotSupportedException();
        public void Present(bool vsync = true) => throw new NotSupportedException();
        public bool TryReadbackTexture2D(
            RhiTextureHandle texture,
            Span<byte> destinationRgba,
            out uint width,
            out uint height) => throw new NotSupportedException();
        public ReadOnlySpan<GpuPassTiming> GetLastGpuPassTimings() => ReadOnlySpan<GpuPassTiming>.Empty;
        public void Dispose() { }
    }
}
