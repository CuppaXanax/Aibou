using System.Diagnostics;
using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.GameTest.Rendering;
using Aibou.Rendering;
using Aibou.Rendering.Materials;
using Aibou.RHI;
using Aibou.RHI.D3D12;
using Aibou.RHI.Vulkan;
using Aibou.Shaders;
using Aibou.Shaders.Contracts;
using Xunit;
using static Aibou.IntegrationTests.MaterialShaderE2ETests;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
public sealed class ReleaseEvidenceE2ETests
{
    private const string ContractId = "d0340000-0000-0000-0000-000000000001";
    private const string WaveEntryId = "d0340000-0000-0000-0000-000000000002";
    private const string PortableEntryId = "d0340000-0000-0000-0000-000000000003";

    private const string WaveComputeSource = """
        StructuredBuffer<uint> inputData : register(t0);
        RWStructuredBuffer<uint> outputData : register(u0);

        [numthreads(8, 1, 1)]
        void WaveMain(uint3 dispatchThreadId : SV_DispatchThreadID)
        {
            uint sum = WaveActiveSum(inputData[dispatchThreadId.x]);
            if (WaveIsFirstLane())
            {
                outputData[0] = sum;
            }
        }
        """;

    private const string PortableComputeSource = """
        StructuredBuffer<uint> inputData : register(t0);
        RWStructuredBuffer<uint> outputData : register(u0);

        [numthreads(1, 1, 1)]
        void PortableMain(uint3 dispatchThreadId : SV_DispatchThreadID)
        {
            uint sum = 0;
            for (uint i = 0; i < 8; i++)
            {
                sum += inputData[i];
            }
            outputData[0] = sum;
        }
        """;

    [Fact]
    public void AnimatedMaterial_UpdatesWarmInstancesWithoutAddingVariants()
    {
        if (!ReleaseEvidenceProbeReports.IsEnabled)
        {
            return;
        }
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("The animated-material release probe requires the Windows D3D12 WARP runner.");
        }

        using IAibouHost host = CreateWarpHost(options =>
        {
            options.EnableFxaa = false;
            options.EnableBloom = false;
            options.EnableMotionBlur = false;
        });
        host.Start();
        ContentManager content = host.Services.GetRequiredService<ContentManager>();
        RendererSubsystem renderer = host.Services.GetRequiredService<RendererSubsystem>();
        IRHIDevice device = host.Services.GetRequiredService<IRHIDevice>();
        renderer.Scene.Tonemap = TonemapMode.None;
        renderer.Scene.Exposure = 1f;
        renderer.Scene.VignetteStrength = 0f;
        renderer.Scene.SunLight.Intensity = 0f;
        renderer.Scene.Sky.SkyIntensity = 0f;
        renderer.Scene.Sky.IblIntensity = 0f;
        renderer.Scene.Camera = MakeCamera(new Vector3(0f, 0f, 3f), Vector3.Zero);

        AssetHandle<AibouMaterial> materialHandle = content.RegisterMaterial(new AibouMaterial
        {
            Name = "ReleaseAnimatedMaterial",
            ShadingModel = MaterialShadingModel.Unlit,
            Vectors = new(StringComparer.OrdinalIgnoreCase)
            {
                [MaterialParameterNames.BaseColor] = new Vector4(1f, 0f, 0f, 1f)
            }
        });
        renderer.Scene.AddInstance(content.RegisterMesh(CreateVerticalQuad(2f, 2f)), materialHandle, Matrix4x4.Identity);
        Assert.True(content.TryGetMaterial(materialHandle, out AibouMaterial? asset));
        MaterialInstance instance = renderer.Materials!.Resolve(materialHandle, asset!);
        Assert.True(instance.Template.TryGetParameterId(MaterialParameterNames.BaseColor, out MaterialParamId baseColor));

        host.RunFrames(8);
        GameTestFrameCapture first = Capture(host, device);
        int variantCount = renderer.ShaderLibrary!.VariantCache.CompiledCount;
        int pipelineCount = renderer.ShaderLibrary.Pipelines.CreatedCount;
        int pipelineMisses = renderer.ShaderLibrary.Pipelines.MissCount;
        long maximumFrameAllocations = 0;
        GameTestFrameCapture? last = null;
        for (int frame = 0; frame < 8; frame++)
        {
            float t = (frame + 1) / 8f;
            long before = GC.GetAllocatedBytesForCurrentThread();
            instance.SetColor(baseColor, new Vector4(t, 0.2f, 1f - t, 1f));
            host.RunFrames(1);
            maximumFrameAllocations = Math.Max(
                maximumFrameAllocations,
                GC.GetAllocatedBytesForCurrentThread() - before);
            last = Capture(host, device);
        }

        Assert.NotNull(last);
        Assert.True(first.MeanRgbDifference(last!) > 0f, "The animated parameter did not change rendered pixels.");
        Assert.Equal(variantCount, renderer.ShaderLibrary.VariantCache.CompiledCount);
        Assert.Equal(pipelineCount, renderer.ShaderLibrary.Pipelines.CreatedCount);
        Assert.Equal(pipelineMisses, renderer.ShaderLibrary.Pipelines.MissCount);

        ReleaseEvidenceProbeReports.Write(
            "animated-material",
            "windows-d3d12-warp",
            new Dictionary<string, double>
            {
                ["allocationsBytes"] = maximumFrameAllocations,
                ["variantCount"] = variantCount,
                ["pipelineCount"] = pipelineCount
            },
            new Dictionary<string, string>
            {
                ["animationSamples"] = "8",
                ["outputChanged"] = "true"
            });
    }

    [Fact]
    public void MixedCapabilityCompute_SelectsAndExecutesDeclaredFallbacks()
    {
        if (!ReleaseEvidenceProbeReports.IsEnabled)
        {
            return;
        }
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("The mixed-capability compute release probe requires the Windows native runner.");
        }
        if (!VulkanTestEnvironment.HasVulkanRuntimeAndSpirvDxc)
        {
            throw new InvalidOperationException("The mixed-capability compute release probe requires a runnable Vulkan device and SPIR-V DXC.");
        }

        string root = ReleaseEvidenceProbeReports.FixtureRoot!;
        using IRHIDevice d3d12 = new D3D12RHIDevice(new D3D12RHIOptions
        {
            InitialWidth = 16,
            InitialHeight = 16
        });
        using IRHIDevice vulkan = new VulkanRHIDevice(new VulkanRHIOptions
        {
            InitialWidth = 16,
            InitialHeight = 16,
            EnableValidation = true
        });

        ComputeObservation dxil = DispatchCapabilitySelectedCompute(
            d3d12,
            new DxcShaderCompiler(cacheDirectory: Path.Combine(root, "compiler-cache", Guid.NewGuid().ToString("N"), "dxil")),
            "dxil");
        ComputeObservation spirv = DispatchCapabilitySelectedCompute(
            vulkan,
            new SpirvDxcShaderCompiler(cacheDirectory: Path.Combine(root, "compiler-cache", Guid.NewGuid().ToString("N"), "spirv")),
            "spirv");
        Assert.False(
            string.Equals(dxil.SelectedEntry, spirv.SelectedEntry, StringComparison.Ordinal),
            $"Expected different declared implementations across actual capabilities; D3D12 waveOps={d3d12.Capabilities.SupportsWaveOps}, Vulkan waveOps={vulkan.Capabilities.SupportsWaveOps}.");

        ReleaseEvidenceProbeReports.Write(
            "mixed-capability-compute",
            "windows-native",
            new Dictionary<string, double>
            {
                ["allocationsBytes"] = Math.Max(dxil.MaximumDispatchAllocations, spirv.MaximumDispatchAllocations),
                ["variantCount"] = dxil.VariantCount + spirv.VariantCount,
                ["archiveBytes"] = dxil.ArchiveBytes + spirv.ArchiveBytes,
                ["cookMilliseconds"] = dxil.CookMilliseconds + spirv.CookMilliseconds,
                ["pipelineCount"] = dxil.PipelineCount + spirv.PipelineCount
            },
            new Dictionary<string, string>
            {
                ["d3d12Entry"] = dxil.SelectedEntry,
                ["d3d12WaveOps"] = d3d12.Capabilities.SupportsWaveOps.ToString(),
                ["vulkanEntry"] = spirv.SelectedEntry,
                ["vulkanWaveOps"] = vulkan.Capabilities.SupportsWaveOps.ToString(),
                ["vulkanOutput"] = spirv.OutputValue?.ToString() ?? "unavailable"
            });
    }

    private static GameTestFrameCapture Capture(IAibouHost host, IRHIDevice device)
    {
        byte[] rgba = ReadBackbuffer(host, out uint width, out uint height);
        return new GameTestFrameCapture(width, height, rgba);
    }

    private static ComputeObservation DispatchCapabilitySelectedCompute(
        IRHIDevice device,
        IShaderCompiler compiler,
        string archiveFormat)
    {
        GeneratedShaderModule module = CreateCapabilityComputeModule();
        var reference = new ShaderEntryReference(
            Guid.Parse(ContractId),
            Guid.Parse(WaveEntryId),
            ShaderStageKind.Compute);
        ShaderCompileRequest request = module.CreateShaderCompileRequest(device, reference);
        var archive = ShaderVariantArchive.Capture(archiveFormat, compiler);
        Stopwatch cook = Stopwatch.StartNew();
        ShaderCompileResult compiled = archive.Compile(request);
        byte[] archiveBytes = archive.ToArray();
        cook.Stop();

        RHIPipelineHandle pipeline = default;
        RHIBufferHandle input = default;
        RHIBufferHandle output = default;
        try
        {
            try
            {
                pipeline = device.CreateComputePipeline(new RHIComputePipelineDesc
                {
                    EntryPoint = request.EntryPoint,
                    ComputeShaderBytecode = compiled.Bytecode
                });
            }
            catch (InvalidOperationException exception)
            {
                throw new InvalidOperationException(
                    $"Failed creating the {archiveFormat} compute pipeline for selected entry '{request.EntryPoint}' " +
                    $"(waveOps={device.Capabilities.SupportsWaveOps}).",
                    exception);
            }
            input = device.CreateBuffer(new RHIBufferDesc(
                8 * sizeof(uint),
                RHIBufferUsage.ShaderResource,
                RHIHeapType.Upload,
                sizeof(uint)));
            output = device.CreateBuffer(new RHIBufferDesc(
                sizeof(uint),
                RHIBufferUsage.UnorderedAccess | RHIBufferUsage.CopySrc,
                RHIHeapType.Default,
                sizeof(uint)));
            device.UploadBufferData(input, new uint[] { 1, 2, 3, 4, 5, 6, 7, 8 });
            Dispatch(device, pipeline, input, output);

            long maxAllocations = 0;
            for (int i = 0; i < 3; i++)
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                Dispatch(device, pipeline, input, output);
                maxAllocations = Math.Max(maxAllocations, GC.GetAllocatedBytesForCurrentThread() - before);
            }

            uint? outputValue = null;
            if (device is VulkanRHIDevice vulkan)
            {
                Span<byte> bytes = stackalloc byte[sizeof(uint)];
                Assert.True(vulkan.TryReadbackBuffer(output, bytes));
                outputValue = BitConverter.ToUInt32(bytes);
                Assert.Equal(36u, outputValue);
            }
            return new(
                request.EntryPoint,
                archive.VariantIdentities.Count,
                archiveBytes.Length,
                cook.Elapsed.TotalMilliseconds,
                1,
                maxAllocations,
                outputValue);
        }
        finally
        {
            device.WaitIdle();
            if (pipeline.IsValid)
            {
                device.DestroyPipeline(pipeline);
            }
            if (input.IsValid)
            {
                device.DestroyBuffer(input);
            }
            if (output.IsValid)
            {
                device.DestroyBuffer(output);
            }
        }
    }

    private static void Dispatch(
        IRHIDevice device,
        RHIPipelineHandle pipeline,
        RHIBufferHandle input,
        RHIBufferHandle output)
    {
        device.BeginFrame();
        IRHICommandList commands = device.AcquireCommandList(RHIQueueType.Compute);
        commands.SetPipeline(pipeline);
        commands.SetShaderResourceBuffer(0, input);
        commands.SetUnorderedAccessBuffer(0, output);
        commands.Dispatch(1, 1, 1);
        device.Submit(commands);
        device.EndFrame();
        device.WaitIdle();
    }

    private static GeneratedShaderModule CreateCapabilityComputeModule()
    {
        var contract = new ShaderContract(
            ContractId,
            "ReleaseMixedCapabilityCompute",
            ShaderContractKind.Program,
            [
                new ShaderContractEntry(
                    WaveEntryId,
                    "WaveMain",
                    ShaderContractStage.Compute,
                    new ShaderStageSignature(),
                    (uint)ShaderFeature.WaveOperations,
                    threadGroupSizeX: 8,
                    threadGroupSizeY: 1,
                    threadGroupSizeZ: 1,
                    fallbackEntryId: PortableEntryId),
                new ShaderContractEntry(
                    PortableEntryId,
                    "PortableMain",
                    ShaderContractStage.Compute,
                    new ShaderStageSignature(),
                    threadGroupSizeX: 1,
                    threadGroupSizeY: 1,
                    threadGroupSizeZ: 1)
            ]);
        return new GeneratedShaderModule(
            "ReleaseMixedCapabilityCompute",
            [
                new GeneratedShaderArtifact(
                    ShaderLanguage.Hlsl,
                    WaveComputeSource,
                    "Hlsl/ReleaseMixedCapabilityCompute/Wave.hlsl",
                    fingerprint: "release-wave-compute-v1",
                    entryIds: [WaveEntryId]),
                new GeneratedShaderArtifact(
                    ShaderLanguage.Hlsl,
                    PortableComputeSource,
                    "Hlsl/ReleaseMixedCapabilityCompute/Portable.hlsl",
                    fingerprint: "release-portable-compute-v1",
                    entryIds: [PortableEntryId])
            ],
            [
                new GeneratedShaderEntry(
                    "WaveMain",
                    ShaderStageKind.Compute,
                    8,
                    1,
                    1,
                    ShaderFeature.WaveOperations,
                    WaveEntryId,
                    PortableEntryId),
                new GeneratedShaderEntry(
                    "PortableMain",
                    ShaderStageKind.Compute,
                    1,
                    1,
                    1,
                    AssetId: PortableEntryId)
            ],
            ShaderFeature.None,
            contract);
    }

    private sealed record ComputeObservation(
        string SelectedEntry,
        int VariantCount,
        int ArchiveBytes,
        double CookMilliseconds,
        int PipelineCount,
        long MaximumDispatchAllocations,
        uint? OutputValue);
}
