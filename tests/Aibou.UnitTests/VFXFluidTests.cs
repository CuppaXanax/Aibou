using System.Buffers.Binary;
using System.Numerics;
using System.Reflection;
using System.Runtime.Versioning;
using Aibou.Content.Assets;
using Aibou.Core.Math;
using Aibou.Rendering.Shaders;
using Aibou.RHI;
using Aibou.RHI.D3D12;
using Aibou.RHI.Vulkan;
using Aibou.Shaders;
using Aibou.Shaders.Contracts;
using Aibou.VFX;
using Xunit;

namespace Aibou.UnitTests;

[Collection("AllocationGate")]
public sealed class VFXFluidTests
{
    [Fact]
    public void RenderPassRegistrationHandlesAndRemovalDoNotLeaveParticleEntries()
    {
        using var device = new FakeFluidRHIDevice();
        using var pool = new GpuParticlePool(device, [new VFXParticle()]);
        using var fluid = new GpuVFXFluid(device, VFXFluidBuilder.Ripples(4, 4).Build());
        var trail = new RibbonTrail(4);
        using var ribbonRenderer = new VFXRibbonRenderer(device, 4);
        using var mesh = new GpuVFXMesh(device,
        [
            new VFXMeshVertex { Position = Vector3.Zero, Normal = Vector3.UnitZ },
            new VFXMeshVertex { Position = Vector3.UnitX, Normal = Vector3.UnitZ },
            new VFXMeshVertex { Position = Vector3.UnitY, Normal = Vector3.UnitZ }
        ], [0u, 1u, 2u]);
        var pass = new VFXRenderPass();
        var simulation = new RHIPipelineHandle(1);

        IDisposable registration = pass.RegisterParticles(pool, simulation);
        Assert.Equal(1, RegistrationCount(pass, "_particles"));
        registration.Dispose();
        registration.Dispose();
        Assert.Equal(0, RegistrationCount(pass, "_particles"));

        pass.AddParticles(pool, simulation);
        pass.RemoveParticles(pool);
        Assert.Equal(0, RegistrationCount(pass, "_particles"));

        pass.AddParticles(pool, simulation);
        pass.Clear();
        Assert.Equal(0, RegistrationCount(pass, "_particles"));

        IDisposable fluidRegistration = pass.RegisterFluid(fluid, CreateFakePipelines());
        IDisposable ribbonRegistration = pass.RegisterRibbon(trail, ribbonRenderer, new RHIPipelineHandle(2));
        IDisposable meshRegistration = pass.RegisterMeshParticles(pool, mesh, new VFXMeshParticleRenderer(),
            new RHIPipelineHandle(3));
        Assert.Equal(1, RegistrationCount(pass, "_fluids"));
        Assert.Equal(1, RegistrationCount(pass, "_ribbons"));
        Assert.Equal(1, RegistrationCount(pass, "_meshParticles"));
        fluidRegistration.Dispose();
        ribbonRegistration.Dispose();
        meshRegistration.Dispose();
        Assert.Equal(0, RegistrationCount(pass, "_fluids"));
        Assert.Equal(0, RegistrationCount(pass, "_ribbons"));
        Assert.Equal(0, RegistrationCount(pass, "_meshParticles"));
    }

    [Fact]
    public void FluidVolumeRegistrationHandlesAndRemovalStayScopedToVolumeEntries()
    {
        using var device = new FakeFluidRHIDevice();
        using var fluid = new GpuVFXFluid(device, VFXFluidBuilder.Smoke(4, 4, 2)
            .PressureIterations(1).Build());
        var pass = new VFXRenderPass();
        VFXFluidPipelines pipelines = CreateFakePipelines();

        IDisposable registration = pass.RegisterFluidVolume(fluid, pipelines, new Vector3(-1f), Vector3.One);
        Assert.Equal(1, RegistrationCount(pass, "_fluidVolumes"));
        registration.Dispose();
        registration.Dispose();
        Assert.Equal(0, RegistrationCount(pass, "_fluidVolumes"));

        pass.AddFluidVolume(fluid, pipelines, new Vector3(-1f), Vector3.One);
        pass.RemoveFluidVolume(fluid);
        Assert.Equal(0, RegistrationCount(pass, "_fluidVolumes"));
    }

    [Fact]
    public void GpuVFXEffectDisposalUnregistersAndReleasesOwnedResources()
    {
        using var device = new FakeFluidRHIDevice();
        using var pool = new GpuParticlePool(device, [new VFXParticle()]);
        var pass = new VFXRenderPass();
        using var effect = new GpuVFXEffect(pass, device);
        effect.AddParticles(pool, new RHIPipelineHandle(12));
        Assert.Equal(1, RegistrationCount(pass, "_particles"));
        Assert.Equal(1, device.LiveBufferCount);

        effect.Dispose();
        effect.Dispose();

        Assert.Equal(0, RegistrationCount(pass, "_particles"));
        Assert.Equal(0, device.LiveBufferCount);
        Assert.Equal(1, device.DestroyedPipelineCount);
    }

    [Fact]
    public void GpuVFXEffectDisposalPreservesSharedPipelines()
    {
        using var device = new FakeFluidRHIDevice();
        using var pool = new GpuParticlePool(device, [new VFXParticle()]);
        var pass = new VFXRenderPass();
        using var effect = new GpuVFXEffect(pass, device, ownsPipelines: false);
        effect.AddParticles(pool, new RHIPipelineHandle(12));

        effect.Dispose();

        Assert.Equal(0, RegistrationCount(pass, "_particles"));
        Assert.Equal(0, device.LiveBufferCount);
        Assert.Equal(0, device.DestroyedPipelineCount);
    }

    [Fact]
    public void MeshParticleRendererExtractsAibouMaterialPbrFactors()
    {
        var material = new AibouMaterial
        {
            Vectors =
            {
                [MaterialParameterNames.BaseColor] = new Vector4(0.2f, 0.4f, 0.6f, 0.8f),
                [MaterialParameterNames.Emissive] = new Vector4(1f, 0.5f, 0.25f, 1f)
            },
            Scalars =
            {
                [MaterialParameterNames.Metallic] = 0.7f,
                [MaterialParameterNames.Roughness] = 0.3f,
                [MaterialParameterNames.EmissiveStrength] = 2f
            }
        };
        var renderer = new VFXMeshParticleRenderer();
        var texture = new RHITextureHandle(28);

        renderer.SetMaterial(material, texture);

        Assert.Equal(new Vector4(0.2f, 0.4f, 0.6f, 0.8f), renderer.BaseColor);
        Assert.Equal(0.7f, renderer.Metallic);
        Assert.Equal(0.3f, renderer.Roughness);
        Assert.Equal(new Vector3(2f, 1f, 0.5f), renderer.Emissive);
        Assert.Equal(texture, renderer.BaseColorTexture);
    }

    [Fact]
    public void FluidVolumeRendererValidatesBoundsAndRaymarchStepCount()
    {
        VFXFluidVolumeRenderer.ValidateBoundsAndSteps(new Vector3(-1f), Vector3.One, 64);

        Assert.Throws<ArgumentException>(() => VFXFluidVolumeRenderer.ValidateBoundsAndSteps(
            Vector3.Zero, Vector3.Zero, 64));
        Assert.Throws<ArgumentException>(() => VFXFluidVolumeRenderer.ValidateBoundsAndSteps(
            new Vector3(float.NaN, 0f, 0f), Vector3.One, 64));
        Assert.Throws<ArgumentOutOfRangeException>(() => VFXFluidVolumeRenderer.ValidateBoundsAndSteps(
            Vector3.Zero, Vector3.One, 7));
        Assert.Throws<ArgumentOutOfRangeException>(() => VFXFluidVolumeRenderer.ValidateBoundsAndSteps(
            Vector3.Zero, Vector3.One, 129));
    }

    private static int RegistrationCount(VFXRenderPass pass, string name) =>
        Assert.IsAssignableFrom<System.Collections.ICollection>(
            typeof(VFXRenderPass).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(pass)).Count;

    [Fact]
    public void UseVFXRegistersConfiguredPassInDefaultRecipe()
    {
        var pass = new VFXRenderPass();
        var options = new Aibou.Rendering.RendererOptions().UseVFX(pass);
        using var recipe = new Aibou.Rendering.RenderGraph.RenderPassRecipe();
        options.ApplyDefault3DRecipe(recipe);
        Assert.Same(pass, Assert.Single(recipe.Passes));
        Assert.Throws<ArgumentNullException>(() => options.UseVFX(null!));
    }

    [Fact]
    public void FluentPresetsAndValidationProduceExpectedDescriptors()
    {
        VFXFluidDescriptor smoke = VFXFluidBuilder.Smoke(64, 96, 1)
            .Wind(new Vector3(4f, 0f, 0f))
            .Emit(VFXFluidEmitter.SmokeNozzle(new Vector3(0.5f, 0.1f, 0.5f), 0.08f, new Vector3(0f, 30f, 0f), Vector3.One))
            .Build();
        Assert.Equal(VFXFluidKind.Smoke, smoke.Kind);
        Assert.Equal(64, smoke.Width);
        Assert.Equal(96, smoke.Height);
        Assert.Equal(1, smoke.Depth);
        Assert.Equal(64 * 96, smoke.CellCount);
        Assert.Equal(VFXFluidBoundary.OpenTop, smoke.Boundary);
        Assert.True(smoke.Buoyancy > 0f);
        Assert.True(smoke.PressureIterations > 0);
        Assert.Equal(1, smoke.Emitters.Length);

        VFXFluidDescriptor ink = VFXFluidBuilder.Ink(32, 32, 4)
            .Nozzle(new Vector3(0.25f, 0.5f, 0.5f), 0.06f, new Vector3(20f, 0f, 0f), new Vector4(0f, 0.9f, 1f, 1f))
            .Build();
        Assert.Equal(VFXFluidKind.Ink, ink.Kind);
        Assert.Equal(4, ink.Depth);
        Assert.Equal(VFXFluidBoundary.Closed, ink.Boundary);

        VFXFluidDescriptor fire = VFXFluidBuilder.Fire(48, 64)
            .Combustion(burnRate: 3f, ignitionTemperature: 0.25f, smokeYield: 0.8f, coolingRate: 1.5f)
            .Emit(VFXFluidEmitter.FireBurner(new Vector3(0.5f, 0.1f, 0.5f), 0.08f, new Vector3(0f, 24f, 0f)))
            .Build();
        Assert.Equal(VFXFluidKind.Fire, fire.Kind);
        Assert.Equal(3f, fire.FuelBurnRate);
        Assert.Equal(0.8f, fire.SmokeYield);

        VFXFluidDescriptor ripples = VFXFluidBuilder.Ripples(64, 64)
            .Boundary(VFXFluidBoundary.Open)
            .Wave(speed: 32f, damping: 0.99f)
            .Drop(new Vector2(0.5f, 0.5f), 0.04f, amplitude: 0.9f)
            .Build();
        Assert.Equal(VFXFluidKind.Ripples, ripples.Kind);
        Assert.Equal(1, ripples.Depth);
        Assert.Equal(0, ripples.PressureIterations);
        Assert.Throws<ArgumentOutOfRangeException>(() => VFXFluidBuilder.Smoke().PressureIterations(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => VFXFluidBuilder.Fire().PressureIterations(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => VFXFluidBuilder.Ink().PressureIterations(0));
        Assert.Equal(32f, ripples.WaveSpeed);
        Assert.Equal(0.99f, ripples.WaveDamping);

        Assert.Throws<ArgumentOutOfRangeException>(() => VFXFluidBuilder.Ripples(32, 32).Size(32, 32, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => VFXFluidBuilder.Smoke().Size(2, 16));
        Assert.Throws<ArgumentOutOfRangeException>(() => VFXFluidBuilder.Smoke().FixedStep(0f));
        Assert.Throws<ArgumentOutOfRangeException>(() => VFXFluidBuilder.Smoke().PressureIterations(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => VFXFluidBuilder.Ripples().Wave(10f, 1.5f));
        Assert.Throws<ArgumentOutOfRangeException>(() => VFXFluidBuilder.Smoke().Emit(new VFXFluidEmitter { Radius = 0f }));
    }

    [Fact]
    public void IncompressibleFluidRecordsBarriersAndPassesWithoutAllocating()
    {
        using var device = new FakeFluidRHIDevice();
        var commands = new RecordingFluidCommandList();
        var descriptor = VFXFluidBuilder.Smoke(16, 16, 1)
            .PressureIterations(4)
            .Emit(VFXFluidEmitter.SmokeNozzle(new Vector3(0.5f, 0.1f, 0.5f), 0.08f, new Vector3(0f, 20f, 0f), Vector3.One))
            .Build();

        VFXFluidPipelines pipelines = CreateFakePipelines();
        using var fluid = new GpuVFXFluid(device, descriptor);
        Assert.NotNull(fluid.Velocity);
        Assert.NotNull(fluid.Pressure);
        Assert.Equal(6, device.LiveBufferCount); // 3 double-buffered grids = 6 buffers.

        // Warm up once, then assert zero managed allocations per step and draw.
        fluid.Step(commands, in pipelines);
        Assert.Equal(1L, fluid.StepCount);

        AllocationGate.AssertZeroAllocation(() =>
        {
            commands.Reset();
            fluid.Step(commands, in pipelines);
            fluid.Draw(commands, pipelines.Display);
        });

        // Expected dispatches for 1 emitter (vel + field splat = 2), AdvectVelocity (1), Divergence (1),
        // PressureJacobi (4), Project (1), AdvectField (1) = 10 compute dispatches.
        Assert.Equal(10, commands.DispatchCount);
        Assert.Equal(1, commands.DrawCount);
        // Each dispatch wraps BeginWrite (SRV->UAV) + EndWrite (UAV->SRV) = 20 barriers.
        Assert.Equal(20, commands.BarrierCount);
        Assert.Equal(10, commands.UavTransitions);
        Assert.Equal(10, commands.SrvTransitions);
        // Expected pipeline order: Splat(vel), Splat(field), AdvectVel, Div, Jacobi x4, Project, AdvectField, Display.
        Assert.Equal(pipelines.Splat, commands.Pipelines[0]);
        Assert.Equal(pipelines.Splat, commands.Pipelines[1]);
        Assert.Equal(pipelines.AdvectVelocity, commands.Pipelines[2]);
        Assert.Equal(pipelines.Divergence, commands.Pipelines[3]);
        Assert.Equal(pipelines.PressureJacobi, commands.Pipelines[4]);
        Assert.Equal(pipelines.PressureJacobi, commands.Pipelines[7]);
        Assert.Equal(pipelines.Project, commands.Pipelines[8]);
        Assert.Equal(pipelines.AdvectField, commands.Pipelines[9]);
        Assert.Equal(pipelines.Display, commands.Pipelines[10]);

        fluid.Dispose();
        Assert.Equal(0, device.LiveBufferCount);
        Assert.Throws<ObjectDisposedException>(() => fluid.Step(commands, in pipelines));
    }

    [Fact]
    public void RipplesFluidUsesSingleGridAndDrainsTransientImpulses()
    {
        using var device = new FakeFluidRHIDevice();
        var commands = new RecordingFluidCommandList();
        var descriptor = VFXFluidBuilder.Ripples(32, 32).Build();
        VFXFluidPipelines pipelines = CreateFakePipelines();

        using var fluid = new GpuVFXFluid(device, descriptor);
        Assert.Null(fluid.Velocity);
        Assert.Null(fluid.Pressure);
        Assert.Equal(2, device.LiveBufferCount); // 1 double-buffered grid = 2 buffers.

        fluid.AddImpulse(VFXFluidEmitter.RippleDrop(new Vector2(0.3f, 0.5f), 0.04f, 0.8f));
        fluid.AddImpulse(VFXFluidEmitter.RippleDrop(new Vector2(0.7f, 0.5f), 0.04f, -0.6f));
        Assert.Equal(2, fluid.PendingImpulseCount);

        fluid.Step(commands, in pipelines);
        Assert.Equal(0, fluid.PendingImpulseCount);
        Assert.Equal(3, commands.DispatchCount); // 2 impulse splats + 1 ripple step.
        Assert.Equal(pipelines.Splat, commands.Pipelines[0]);
        Assert.Equal(pipelines.Splat, commands.Pipelines[1]);
        Assert.Equal(pipelines.RippleStep, commands.Pipelines[2]);

        // Next step with no impulses runs only RippleStep.
        commands.Reset();
        fluid.Step(commands, in pipelines);
        Assert.Equal(1, commands.DispatchCount);
        Assert.Equal(pipelines.RippleStep, commands.Pipelines[0]);

        // Verify queue capacity and ClearImpulses.
        for (int i = 0; i < 32; i++)
        {
            fluid.AddImpulse(VFXFluidEmitter.RippleDrop(new Vector2(0.5f, 0.5f), 0.05f));
        }
        Assert.Throws<InvalidOperationException>(() =>
            fluid.AddImpulse(VFXFluidEmitter.RippleDrop(new Vector2(0.5f, 0.5f), 0.05f)));
        fluid.ClearImpulses();
        Assert.Equal(0, fluid.PendingImpulseCount);
    }

    [Fact]
    [SupportedOSPlatform("windows10.0")]
    public void AllFluidShadersCompileOfflineToDxilAndSpirv()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        string cacheDirectory = Path.Combine(AppContext.BaseDirectory, "VFXFluidOfflineShaderTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(cacheDirectory);
        try
        {
            DxcShaderCompiler dxil;
            SpirvDxcShaderCompiler spirv;
            try
            {
                dxil = new DxcShaderCompiler(cacheDirectory: Path.Combine(cacheDirectory, "dxil"));
                spirv = new SpirvDxcShaderCompiler(cacheDirectory: Path.Combine(cacheDirectory, "spirv"));
            }
            catch (FileNotFoundException)
            {
                return;
            }

            (GeneratedShaderModule Module, ShaderProgramReference Program)[] computeShaders =
            [
                (VFXFluidShaders.Splat, VFXFluidShaders.SplatPass),
                (VFXFluidShaders.AdvectVelocity, VFXFluidShaders.AdvectVelocityPass),
                (VFXFluidShaders.Divergence, VFXFluidShaders.DivergencePass),
                (VFXFluidShaders.PressureJacobi, VFXFluidShaders.PressureJacobiPass),
                (VFXFluidShaders.Project, VFXFluidShaders.ProjectPass),
                (VFXFluidShaders.AdvectField, VFXFluidShaders.AdvectFieldPass),
                (VFXFluidShaders.RippleStep, VFXFluidShaders.RippleStepPass)
            ];

            foreach ((GeneratedShaderModule module, ShaderProgramReference program) in computeShaders)
            {
                var resolved = ShaderProgramContractResolver.ResolveProgram(module, program);
                Assert.Equal(ShaderProgramKind.Compute, resolved.Descriptor.Kind);
                Assert.Single(resolved.Entries);
                var entry = resolved.Entries[0];
                string hlsl = module.GetArtifact(ShaderLanguage.Hlsl)?.Source ?? string.Empty;
                Assert.False(string.IsNullOrWhiteSpace(hlsl));
                var layout = module.CreateSelectedLayout(entry.Name);
                Assert.NotNull(layout);

                CompileAndVerify(dxil, module.Name, hlsl, entry.Name, ShaderStage.Compute, spirv: false);
                CompileAndVerify(spirv, module.Name, hlsl, entry.Name, ShaderStage.Compute, spirv: true);
            }

            // Verify both slice display and world-space volume shaders compile for both backends.
            (GeneratedShaderModule Module, ShaderProgramReference Program)[] graphicsShaders =
            {
                (VFXFluidShaders.Display, VFXFluidShaders.DisplayPass),
                (VFXFluidShaders.Volume, VFXFluidShaders.VolumePass)
            };
            foreach ((GeneratedShaderModule module, ShaderProgramReference program) in graphicsShaders)
            {
                var resolved = ShaderProgramContractResolver.ResolveProgram(module, program);
                Assert.Equal(ShaderProgramKind.Graphics, resolved.Descriptor.Kind);
                string hlsl = module.GetArtifact(ShaderLanguage.Hlsl)?.Source ?? string.Empty;
                Assert.False(string.IsNullOrWhiteSpace(hlsl));
                foreach (var entry in resolved.Entries)
                {
                    ShaderStage stage = entry.Stage == ShaderStageKind.Vertex ? ShaderStage.Vertex : ShaderStage.Pixel;
                    CompileAndVerify(dxil, module.Name, hlsl, entry.Name, stage, spirv: false);
                    CompileAndVerify(spirv, module.Name, hlsl, entry.Name, stage, spirv: true);
                }
            }
        }
        finally
        {
            if (Directory.Exists(cacheDirectory))
            {
                Directory.Delete(cacheDirectory, recursive: true);
            }
        }
    }

    private static void CompileAndVerify(
        IShaderCompiler compiler,
        string name,
        string hlsl,
        string entryPoint,
        ShaderStage stage,
        bool spirv)
    {
        ShaderCompileResult compiled = compiler.Compile(new ShaderCompileRequest(name, hlsl, entryPoint, stage));
        Assert.True(compiled.Bytecode.Length >= 16);
        uint expectedMagic = spirv ? 0x07230203u : 0x43425844u;
        Assert.Equal(expectedMagic, BinaryPrimitives.ReadUInt32LittleEndian(compiled.Bytecode));
    }

    private static VFXFluidPipelines CreateFakePipelines() => new()
    {
        Splat = new RHIPipelineHandle(1),
        AdvectVelocity = new RHIPipelineHandle(2),
        Divergence = new RHIPipelineHandle(3),
        PressureJacobi = new RHIPipelineHandle(4),
        Project = new RHIPipelineHandle(5),
        AdvectField = new RHIPipelineHandle(6),
        RippleStep = new RHIPipelineHandle(7),
        Display = new RHIPipelineHandle(8),
        Volume = new RHIPipelineHandle(9)
    };

    private sealed class FakeFluidRHIDevice : IRHIDevice
    {
        private uint _nextHandle = 1;
        public int LiveBufferCount { get; private set; }
        public int DestroyedPipelineCount { get; private set; }

        public string BackendName => "FakeFluid";
        public RHIFormat BackBufferFormat => RHIFormat.R8G8B8A8_UNorm;
        public RHIDeviceCapabilities Capabilities => default;
        public ulong CurrentFrameIndex => 0;
        public int FrameLatency => 1;
        public bool HasSwapChain => false;
        public double LastGpuFrameTimeMs => 0;
        public double LastFrameFenceWaitMs => 0;
        public ulong LastFrameUploadBytes => 0;
        public int PendingDeferredReleases => 0;

        public RHIBufferHandle CreateBuffer(in RHIBufferDesc desc)
        {
            LiveBufferCount++;
            return new RHIBufferHandle(_nextHandle++);
        }

        public void DestroyBuffer(RHIBufferHandle handle)
        {
            if (handle.IsValid)
            {
                LiveBufferCount--;
            }
        }

        public void UploadBufferData<T>(RHIBufferHandle handle, ReadOnlySpan<T> data, ulong dstOffsetBytes = 0) where T : unmanaged { }
        public RHITextureHandle CreateTexture(in RHITextureDesc desc) => new(_nextHandle++);
        public void DestroyTexture(RHITextureHandle handle) { }
        public void UploadTexture2D(RHITextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height) { }
        public void UploadTextureRegion2D(RHITextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint x, uint y, uint width, uint height, uint sourceRowStrideBytes = 0) => throw new NotSupportedException();
        public void UploadTextureMip(RHITextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height, uint mipLevel) => throw new NotSupportedException();
        public RHIPipelineHandle CreateGraphicsPipeline(RHIGraphicsPipelineDesc desc) => throw new NotSupportedException();
        public RHIPipelineHandle CreateComputePipeline(RHIComputePipelineDesc desc) => throw new NotSupportedException();
        public void DestroyPipeline(RHIPipelineHandle handle)
        {
            if (handle.IsValid)
            {
                DestroyedPipelineCount++;
            }
        }
        public BindlessDescriptorIndex GetBindlessIndex(RHIBufferHandle handle) => default;
        public BindlessDescriptorIndex GetBindlessIndex(RHITextureHandle handle) => default;
        public BindlessDescriptorIndex GetBindlessUavIndex(RHITextureHandle handle) => default;
        public IRHICommandList AcquireCommandList(RHIQueueType queueType = RHIQueueType.Graphics) => throw new NotSupportedException();
        public void Submit(IRHICommandList commandList) { }
        public void BeginFrame() { }
        public void EndFrame() { }
        public void Present(bool vsync = true) { }
        public void WaitIdle() { }
        public void ConfigureSwapChain(nint windowHandle, uint width, uint height) { }
        public void ResizeSwapChain(uint width, uint height) { }
        public RHITextureHandle GetBackBufferTexture() => default;
        public ReadOnlySpan<GpuPassTiming> GetLastGpuPassTimings() => ReadOnlySpan<GpuPassTiming>.Empty;
        public bool TryReadbackTexture2D(RHITextureHandle texture, Span<byte> destinationRgba, out uint width, out uint height)
        {
            width = 0;
            height = 0;
            return false;
        }
        public void Dispose() { }
    }

    private sealed class RecordingFluidCommandList : IRHICommandList
    {
        private readonly RHIPipelineHandle[] _pipelines = new RHIPipelineHandle[64];
        private int _pipelineCount;

        public ReadOnlySpan<RHIPipelineHandle> Pipelines => _pipelines.AsSpan(0, _pipelineCount);
        public int DispatchCount { get; private set; }
        public int DrawCount { get; private set; }
        public int BarrierCount { get; private set; }
        public int UavTransitions { get; private set; }
        public int SrvTransitions { get; private set; }

        public void Reset()
        {
            _pipelineCount = 0;
            DispatchCount = 0;
            DrawCount = 0;
            BarrierCount = 0;
            UavTransitions = 0;
            SrvTransitions = 0;
        }

        public RHIQueueType QueueType => RHIQueueType.Graphics;
        public void BeginProfileScope(string name) { }
        public void EndProfileScope() { }
        public void ResourceBarrier(ReadOnlySpan<RHIResourceBarrier> barriers)
        {
            for (int i = 0; i < barriers.Length; i++)
            {
                BarrierCount++;
                if (barriers[i].Before == RHIResourceState.ShaderResource && barriers[i].After == RHIResourceState.UnorderedAccess)
                {
                    UavTransitions++;
                }
                else if (barriers[i].Before == RHIResourceState.UnorderedAccess && barriers[i].After == RHIResourceState.ShaderResource)
                {
                    SrvTransitions++;
                }
            }
        }
        public void SetRenderTargets(ReadOnlySpan<RHITextureHandle> colorTargets, RHITextureHandle depthTarget = default) { }
        public void ClearRenderTarget(RHITextureHandle target, Color4 color) { }
        public void ClearDepthStencil(RHITextureHandle target, float depth = 1, byte stencil = 0) { }
        public void SetViewport(in RHIViewport viewport) { }
        public void SetScissor(in RHIScissorRect scissor) { }
        public void SetPipeline(RHIPipelineHandle pipeline)
        {
            if (_pipelineCount < _pipelines.Length)
            {
                _pipelines[_pipelineCount++] = pipeline;
            }
        }
        public void SetStencilReference(uint reference) { }
        public void SetBlendConstant(Color4 factor) { }
        public void SetShaderConstants(uint group, uint binding, ReadOnlySpan<uint> values) { }
        public void SetShaderBuffer(uint group, uint binding, RHIBindingKind kind, RHIBufferHandle buffer, ulong offsetBytes = 0) { }
        public void SetShaderTexture(uint group, uint binding, RHITextureHandle texture, bool writable = false) { }
        public void SetShaderSampler(uint group, uint binding, RHIBindingSamplerType sampler) { }
        public void SetRootConstants(uint rootSlot, ReadOnlySpan<uint> values) { }
        public void SetConstantBuffer(uint rootSlot, RHIBufferHandle buffer, ulong offsetBytes = 0) { }
        public void SetShaderResourceBuffer(uint rootSlot, RHIBufferHandle buffer, ulong offsetBytes = 0) { }
        public void SetUnorderedAccessBuffer(uint rootSlot, RHIBufferHandle buffer, ulong offsetBytes = 0) { }
        public void SetTexture(uint slot, RHITextureHandle texture) { }
        public void SetVertexBuffer(uint slot, RHIBufferHandle buffer, uint strideBytes, uint offsetBytes = 0) { }
        public void SetIndexBuffer(RHIBufferHandle buffer, RHIFormat format = RHIFormat.R32_UInt, uint offsetBytes = 0) { }
        public void DrawIndexedInstanced(uint indexCount, uint instanceCount = 1, uint startIndex = 0, int baseVertex = 0, uint startInstance = 0) { }
        public void DrawInstanced(uint vertexCount, uint instanceCount = 1, uint startVertex = 0, uint startInstance = 0) => DrawCount++;
        public void DrawIndexedIndirect(RHIBufferHandle argsBuffer, uint maxCommandCount, uint argsOffsetBytes = 0) { }
        public void DrawIndirect(RHIBufferHandle argsBuffer, uint maxCommandCount = 1, uint argsOffsetBytes = 0) { }
        public void Dispatch(uint groupCountX, uint groupCountY, uint groupCountZ) => DispatchCount++;
        public void DispatchIndirect(RHIBufferHandle argsBuffer, uint argsOffsetBytes = 0) { }
        public void CopyBuffer(RHIBufferHandle dst, ulong dstOffset, RHIBufferHandle src, ulong srcOffset, ulong sizeBytes) { }
        public void CopyTexture(RHITextureHandle dst, RHITextureHandle src) { }
        public void CopyTextureRegion(RHITextureHandle dst, uint dstX, uint dstY, RHITextureHandle src, uint srcX, uint srcY, uint width, uint height) { }
    }
}
