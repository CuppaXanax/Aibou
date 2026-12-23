using System.Text;
using Aibou.Core.Hosting;
using Aibou.Rendering;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;
using Aibou.Rhi.WebGpu;
using Aibou.Shaders;
using Aibou.Shaders.Contracts;
using Aibou.Shaders.Cooker;
using Xunit;

namespace Aibou.UnitTests;

public sealed class GeneratedShaderModuleCompilationTests
{
    [Fact]
    public void DeviceSelectsOnlyTheDeclaredFallbackAndReplaysItsCookedKey()
    {
        const string id = "00000000-0000-0000-0000-000000000001";
        const string wave = "00000000-0000-0000-0000-000000000002";
        const string basic = "00000000-0000-0000-0000-000000000003";
        var contract = new ShaderContract(id, "Compute", ShaderContractKind.Program, [
            new(wave, "Fast", ShaderContractStage.Compute, new(), (uint)ShaderFeature.WaveOperations, fallbackEntryId: basic),
            new(basic, "Basic", ShaderContractStage.Compute, new())
        ]);
        var module = new GeneratedShaderModule("Compute", [
            new(ShaderLanguage.Hlsl, "wave", "fast", fingerprint: "wave-v1", entryIds: [wave]),
            new(ShaderLanguage.Hlsl, "portable", "basic", fingerprint: "basic-v1", entryIds: [basic])
        ], [
            new("Fast", ShaderStageKind.Compute, RequiredFeatures: ShaderFeature.WaveOperations, AssetId: wave, FallbackEntryId: basic),
            new("Basic", ShaderStageKind.Compute, AssetId: basic)
        ], ShaderFeature.None, contract);
        var target = RhiShaderTarget.Hlsl6_6;
        var fast = new ShaderEntryReference(Guid.Parse(id), Guid.Parse(wave), ShaderStageKind.Compute);
        using var device = CreateCapabilityTestDevice(target, new("Base", 0, false, 6, 0, 0, 0, 0, false, false));
        var selected = module.CreateShaderCompileRequest(device, fast);
        Assert.Equal("Basic", selected.EntryPoint);
        Assert.Equal(selected, module.CreateShaderCompileRequest(device, "Fast"));
        Assert.Equal("Fast", module.CreateShaderCompileRequest(target, fast).EntryPoint);
        var archive = ShaderVariantArchive.Capture("dxil", new SourceEchoCompiler());
        archive.Compile(module.CreateShaderCompileRequest(target, fast));
        var incomplete = ShaderVariantArchive.Open("dxil", archive.ToArray());
        Assert.Throws<InvalidOperationException>(() => incomplete.Compile(selected));
        archive.Compile(module.CreateShaderCompileRequest(target, "Basic"));
        var complete = ShaderVariantArchive.Open("dxil", archive.ToArray());
        Assert.Equal("portable", Encoding.UTF8.GetString(complete.Compile(selected with { Source = "" }).Bytecode));

        var defines = new Dictionary<string, string> { ["DETAIL"] = "1" };
        ShaderSet set = new([], [], [new("desktop", ShaderCapabilityFlags.None, [])],
            extraGeneratedShaderEntries: [new(module, "Fast", Defines: defines)]);
        var cooked = ShaderVariantArchive.Open("dxil", ShaderSetCooker.Cook(
            set, "dxil", target, new InMemoryShaderSourceProvider(), new SourceEchoCompiler()));
        Assert.Equal("portable", Encoding.UTF8.GetString(cooked.Compile(selected with { Defines = defines }).Bytecode));
        Assert.Throws<InvalidOperationException>(() => cooked.Compile(selected));
    }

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
        Assert.Single(archive.VariantIdentities);

        byte[] packagedBytes = archive.ToArray();
        ShaderVariantArchive packaged = ShaderVariantArchive.Open("wgsl", packagedBytes);
        ShaderCompileRequest sameRequest = module.CreateShaderCompileRequest(device, "Main", "NewLabel");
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
