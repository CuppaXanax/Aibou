using System.Buffers.Binary;
using System.Numerics;
using System.Reflection;
using System.Runtime.Versioning;
using Aibou.Content.Assets;
using Aibou.Core.Math;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;
using Aibou.Rhi.D3D12;
using Aibou.Rhi.Vulkan;
using Aibou.Shaders;
using Aibou.Shaders.Contracts;
using Aibou.Vfx;
using Xunit;

namespace Aibou.UnitTests;

[Collection("AllocationGate")]
public sealed class VfxFluidTests
{
    [Fact]
    public void RenderPassRegistrationHandlesAndRemovalDoNotLeaveParticleEntries()
    {
        using var device = new FakeFluidRhiDevice();
        using var pool = new GpuParticlePool(device, [new VfxParticle()]);
        using var fluid = new GpuVfxFluid(device, VfxFluidBuilder.Ripples(4, 4).Build());
        var trail = new RibbonTrail(4);
        using var ribbonRenderer = new VfxRibbonRenderer(device, 4);
        using var mesh = new GpuVfxMesh(device,
        [
            new VfxMeshVertex { Position = Vector3.Zero, Normal = Vector3.UnitZ },
            new VfxMeshVertex { Position = Vector3.UnitX, Normal = Vector3.UnitZ },
            new VfxMeshVertex { Position = Vector3.UnitY, Normal = Vector3.UnitZ }
        ], [0u, 1u, 2u]);
        var pass = new VfxRenderPass();
        var simulation = new RhiPipelineHandle(1);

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
        IDisposable ribbonRegistration = pass.RegisterRibbon(trail, ribbonRenderer, new RhiPipelineHandle(2));
        IDisposable meshRegistration = pass.RegisterMeshParticles(pool, mesh, new VfxMeshParticleRenderer(),
            new RhiPipelineHandle(3));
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
        using var device = new FakeFluidRhiDevice();
        using var fluid = new GpuVfxFluid(device, VfxFluidBuilder.Smoke(4, 4, 2)
            .PressureIterations(1).Build());
        var pass = new VfxRenderPass();
        VfxFluidPipelines pipelines = CreateFakePipelines();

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
    public void GpuVfxEffectDisposalUnregistersAndReleasesOwnedResources()
    {
        using var device = new FakeFluidRhiDevice();
        using var pool = new GpuParticlePool(device, [new VfxParticle()]);
        var pass = new VfxRenderPass();
        using var effect = new GpuVfxEffect(pass, device);
        effect.AddParticles(pool, new RhiPipelineHandle(12));
        Assert.Equal(1, RegistrationCount(pass, "_particles"));
        Assert.Equal(1, device.LiveBufferCount);

        effect.Dispose();
        effect.Dispose();

        Assert.Equal(0, RegistrationCount(pass, "_particles"));
        Assert.Equal(0, device.LiveBufferCount);
        Assert.Equal(1, device.DestroyedPipelineCount);
    }

    [Fact]
    public void GpuVfxEffectDisposalPreservesSharedPipelines()
    {
        using var device = new FakeFluidRhiDevice();
        using var pool = new GpuParticlePool(device, [new VfxParticle()]);
        var pass = new VfxRenderPass();
        using var effect = new GpuVfxEffect(pass, device, ownsPipelines: false);
        effect.AddParticles(pool, new RhiPipelineHandle(12));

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
        var renderer = new VfxMeshParticleRenderer();
        var texture = new RhiTextureHandle(28);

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
        VfxFluidVolumeRenderer.ValidateBoundsAndSteps(new Vector3(-1f), Vector3.One, 64);

        Assert.Throws<ArgumentException>(() => VfxFluidVolumeRenderer.ValidateBoundsAndSteps(
            Vector3.Zero, Vector3.Zero, 64));
        Assert.Throws<ArgumentException>(() => VfxFluidVolumeRenderer.ValidateBoundsAndSteps(
            new Vector3(float.NaN, 0f, 0f), Vector3.One, 64));
        Assert.Throws<ArgumentOutOfRangeException>(() => VfxFluidVolumeRenderer.ValidateBoundsAndSteps(
            Vector3.Zero, Vector3.One, 7));
        Assert.Throws<ArgumentOutOfRangeException>(() => VfxFluidVolumeRenderer.ValidateBoundsAndSteps(
            Vector3.Zero, Vector3.One, 129));
    }

    private static int RegistrationCount(VfxRenderPass pass, string name) =>
        Assert.IsAssignableFrom<System.Collections.ICollection>(
            typeof(VfxRenderPass).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(pass)).Count;

    [Fact]
    public void UseVfxRegistersConfiguredPassInDefaultRecipe()
    {
        var pass = new VfxRenderPass();
        var options = new Aibou.Rendering.RendererOptions().UseVfx(pass);
        using var recipe = new Aibou.Rendering.RenderGraph.RenderPassRecipe();
        options.ApplyDefault3DRecipe(recipe);
        Assert.Same(pass, Assert.Single(recipe.Passes));
        Assert.Throws<ArgumentNullException>(() => options.UseVfx(null!));
    }

    [Fact]
    public void FluentPresetsAndValidationProduceExpectedDescriptors()
    {
        VfxFluidDescriptor smoke = VfxFluidBuilder.Smoke(64, 96, 1)
            .Wind(new Vector3(4f, 0f, 0f))
            .Emit(VfxFluidEmitter.SmokeNozzle(new Vector3(0.5f, 0.1f, 0.5f), 0.08f, new Vector3(0f, 30f, 0f), Vector3.One))
            .Build();
        Assert.Equal(VfxFluidKind.Smoke, smoke.Kind);
        Assert.Equal(64, smoke.Width);
        Assert.Equal(96, smoke.Height);
        Assert.Equal(1, smoke.Depth);
        Assert.Equal(64 * 96, smoke.CellCount);
        Assert.Equal(VfxFluidBoundary.OpenTop, smoke.Boundary);
        Assert.True(smoke.Buoyancy > 0f);
        Assert.True(smoke.PressureIterations > 0);
        Assert.Equal(1, smoke.Emitters.Length);

        VfxFluidDescriptor ink = VfxFluidBuilder.Ink(32, 32, 4)
            .Nozzle(new Vector3(0.25f, 0.5f, 0.5f), 0.06f, new Vector3(20f, 0f, 0f), new Vector4(0f, 0.9f, 1f, 1f))
            .Build();
        Assert.Equal(VfxFluidKind.Ink, ink.Kind);
        Assert.Equal(4, ink.Depth);
        Assert.Equal(VfxFluidBoundary.Closed, ink.Boundary);

        VfxFluidDescriptor fire = VfxFluidBuilder.Fire(48, 64)
            .Combustion(burnRate: 3f, ignitionTemperature: 0.25f, smokeYield: 0.8f, coolingRate: 1.5f)
            .Emit(VfxFluidEmitter.FireBurner(new Vector3(0.5f, 0.1f, 0.5f), 0.08f, new Vector3(0f, 24f, 0f)))
            .Build();
        Assert.Equal(VfxFluidKind.Fire, fire.Kind);
        Assert.Equal(3f, fire.FuelBurnRate);
        Assert.Equal(0.8f, fire.SmokeYield);

        VfxFluidDescriptor ripples = VfxFluidBuilder.Ripples(64, 64)
            .Boundary(VfxFluidBoundary.Open)
            .Wave(speed: 32f, damping: 0.99f)
            .Drop(new Vector2(0.5f, 0.5f), 0.04f, amplitude: 0.9f)
            .Build();
        Assert.Equal(VfxFluidKind.Ripples, ripples.Kind);
        Assert.Equal(1, ripples.Depth);
        Assert.Equal(0, ripples.PressureIterations);
        Assert.Throws<ArgumentOutOfRangeException>(() => VfxFluidBuilder.Smoke().PressureIterations(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => VfxFluidBuilder.Fire().PressureIterations(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => VfxFluidBuilder.Ink().PressureIterations(0));
        Assert.Equal(32f, ripples.WaveSpeed);
        Assert.Equal(0.99f, ripples.WaveDamping);

        Assert.Throws<ArgumentOutOfRangeException>(() => VfxFluidBuilder.Ripples(32, 32).Size(32, 32, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => VfxFluidBuilder.Smoke().Size(2, 16));
        Assert.Throws<ArgumentOutOfRangeException>(() => VfxFluidBuilder.Smoke().FixedStep(0f));
        Assert.Throws<ArgumentOutOfRangeException>(() => VfxFluidBuilder.Smoke().PressureIterations(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => VfxFluidBuilder.Ripples().Wave(10f, 1.5f));
        Assert.Throws<ArgumentOutOfRangeException>(() => VfxFluidBuilder.Smoke().Emit(new VfxFluidEmitter { Radius = 0f }));
    }

    [Fact]
    public void IncompressibleFluidRecordsBarriersAndPassesWithoutAllocating()
    {
        using var device = new FakeFluidRhiDevice();
        var commands = new RecordingFluidCommandList();
        var descriptor = VfxFluidBuilder.Smoke(16, 16, 1)
            .PressureIterations(4)
            .Emit(VfxFluidEmitter.SmokeNozzle(new Vector3(0.5f, 0.1f, 0.5f), 0.08f, new Vector3(0f, 20f, 0f), Vector3.One))
            .Build();

        VfxFluidPipelines pipelines = CreateFakePipelines();
        using var fluid = new GpuVfxFluid(device, descriptor);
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
        using var device = new FakeFluidRhiDevice();
        var commands = new RecordingFluidCommandList();
        var descriptor = VfxFluidBuilder.Ripples(32, 32).Build();
        VfxFluidPipelines pipelines = CreateFakePipelines();

        using var fluid = new GpuVfxFluid(device, descriptor);
        Assert.Null(fluid.Velocity);
        Assert.Null(fluid.Pressure);
        Assert.Equal(2, device.LiveBufferCount); // 1 double-buffered grid = 2 buffers.

        fluid.AddImpulse(VfxFluidEmitter.RippleDrop(new Vector2(0.3f, 0.5f), 0.04f, 0.8f));
        fluid.AddImpulse(VfxFluidEmitter.RippleDrop(new Vector2(0.7f, 0.5f), 0.04f, -0.6f));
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
            fluid.AddImpulse(VfxFluidEmitter.RippleDrop(new Vector2(0.5f, 0.5f), 0.05f));
        }
        Assert.Throws<InvalidOperationException>(() =>
            fluid.AddImpulse(VfxFluidEmitter.RippleDrop(new Vector2(0.5f, 0.5f), 0.05f)));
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

        string cacheDirectory = Path.Combine(AppContext.BaseDirectory, "VfxFluidOfflineShaderTests", Guid.NewGuid().ToString("N"));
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
                (VfxFluidShaders.Splat, VfxFluidShaders.SplatPass),
                (VfxFluidShaders.AdvectVelocity, VfxFluidShaders.AdvectVelocityPass),
                (VfxFluidShaders.Divergence, VfxFluidShaders.DivergencePass),
                (VfxFluidShaders.PressureJacobi, VfxFluidShaders.PressureJacobiPass),
                (VfxFluidShaders.Project, VfxFluidShaders.ProjectPass),
                (VfxFluidShaders.AdvectField, VfxFluidShaders.AdvectFieldPass),
                (VfxFluidShaders.RippleStep, VfxFluidShaders.RippleStepPass)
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
                (VfxFluidShaders.Display, VfxFluidShaders.DisplayPass),
                (VfxFluidShaders.Volume, VfxFluidShaders.VolumePass)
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

    private static VfxFluidPipelines CreateFakePipelines() => new()
    {
        Splat = new RhiPipelineHandle(1),
        AdvectVelocity = new RhiPipelineHandle(2),
        Divergence = new RhiPipelineHandle(3),
        PressureJacobi = new RhiPipelineHandle(4),
        Project = new RhiPipelineHandle(5),
        AdvectField = new RhiPipelineHandle(6),
        RippleStep = new RhiPipelineHandle(7),
        Display = new RhiPipelineHandle(8),
        Volume = new RhiPipelineHandle(9)
    };

    private sealed class FakeFluidRhiDevice : IRhiDevice
    {
        private uint _nextHandle = 1;
        public int LiveBufferCount { get; private set; }
        public int DestroyedPipelineCount { get; private set; }

        public string BackendName => "FakeFluid";
        public RhiFormat BackBufferFormat => RhiFormat.R8G8B8A8_UNorm;
        public RhiDeviceCapabilities Capabilities => default;
        public ulong CurrentFrameIndex => 0;
        public int FrameLatency => 1;
        public bool HasSwapChain => false;
        public double LastGpuFrameTimeMs => 0;
        public double LastFrameFenceWaitMs => 0;
        public ulong LastFrameUploadBytes => 0;
        public int PendingDeferredReleases => 0;

        public RhiBufferHandle CreateBuffer(in RhiBufferDesc desc)
        {
            LiveBufferCount++;
            return new RhiBufferHandle(_nextHandle++);
        }

        public void DestroyBuffer(RhiBufferHandle handle)
        {
            if (handle.IsValid)
            {
                LiveBufferCount--;
            }
        }

        public void UploadBufferData<T>(RhiBufferHandle handle, ReadOnlySpan<T> data, ulong dstOffsetBytes = 0) where T : unmanaged { }
        public RhiTextureHandle CreateTexture(in RhiTextureDesc desc) => new(_nextHandle++);
        public void DestroyTexture(RhiTextureHandle handle) { }
        public void UploadTexture2D(RhiTextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height) { }
        public void UploadTextureRegion2D(RhiTextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint x, uint y, uint width, uint height, uint sourceRowStrideBytes = 0) => throw new NotSupportedException();
        public void UploadTextureMip(RhiTextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height, uint mipLevel) => throw new NotSupportedException();
        public RhiPipelineHandle CreateGraphicsPipeline(RhiGraphicsPipelineDesc desc) => throw new NotSupportedException();
        public RhiPipelineHandle CreateComputePipeline(RhiComputePipelineDesc desc) => throw new NotSupportedException();
        public void DestroyPipeline(RhiPipelineHandle handle)
        {
            if (handle.IsValid)
            {
                DestroyedPipelineCount++;
            }
        }
        public BindlessDescriptorIndex GetBindlessIndex(RhiBufferHandle handle) => default;
        public BindlessDescriptorIndex GetBindlessIndex(RhiTextureHandle handle) => default;
        public BindlessDescriptorIndex GetBindlessUavIndex(RhiTextureHandle handle) => default;
        public IRhiCommandList AcquireCommandList(RhiQueueType queueType = RhiQueueType.Graphics) => throw new NotSupportedException();
        public void Submit(IRhiCommandList commandList) { }
        public void BeginFrame() { }
        public void EndFrame() { }
        public void Present(bool vsync = true) { }
        public void WaitIdle() { }
        public void ConfigureSwapChain(nint windowHandle, uint width, uint height) { }
        public void ResizeSwapChain(uint width, uint height) { }
        public RhiTextureHandle GetBackBufferTexture() => default;
        public ReadOnlySpan<GpuPassTiming> GetLastGpuPassTimings() => ReadOnlySpan<GpuPassTiming>.Empty;
        public bool TryReadbackTexture2D(RhiTextureHandle texture, Span<byte> destinationRgba, out uint width, out uint height)
        {
            width = 0;
            height = 0;
            return false;
        }
        public void Dispose() { }
    }

    private sealed class RecordingFluidCommandList : IRhiCommandList
    {
        private readonly RhiPipelineHandle[] _pipelines = new RhiPipelineHandle[64];
        private int _pipelineCount;

        public ReadOnlySpan<RhiPipelineHandle> Pipelines => _pipelines.AsSpan(0, _pipelineCount);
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

        public RhiQueueType QueueType => RhiQueueType.Graphics;
        public void BeginProfileScope(string name) { }
        public void EndProfileScope() { }
        public void ResourceBarrier(ReadOnlySpan<RhiResourceBarrier> barriers)
        {
            for (int i = 0; i < barriers.Length; i++)
            {
                BarrierCount++;
                if (barriers[i].Before == RhiResourceState.ShaderResource && barriers[i].After == RhiResourceState.UnorderedAccess)
                {
                    UavTransitions++;
                }
                else if (barriers[i].Before == RhiResourceState.UnorderedAccess && barriers[i].After == RhiResourceState.ShaderResource)
                {
                    SrvTransitions++;
                }
            }
        }
        public void SetRenderTargets(ReadOnlySpan<RhiTextureHandle> colorTargets, RhiTextureHandle depthTarget = default) { }
        public void ClearRenderTarget(RhiTextureHandle target, Color4 color) { }
        public void ClearDepthStencil(RhiTextureHandle target, float depth = 1, byte stencil = 0) { }
        public void SetViewport(in RhiViewport viewport) { }
        public void SetScissor(in RhiScissorRect scissor) { }
        public void SetPipeline(RhiPipelineHandle pipeline)
        {
            if (_pipelineCount < _pipelines.Length)
            {
                _pipelines[_pipelineCount++] = pipeline;
            }
        }
        public void SetStencilReference(uint reference) { }
        public void SetBlendConstant(Color4 factor) { }
        public void SetShaderConstants(uint group, uint binding, ReadOnlySpan<uint> values) { }
        public void SetShaderBuffer(uint group, uint binding, RhiBindingKind kind, RhiBufferHandle buffer, ulong offsetBytes = 0) { }
        public void SetShaderTexture(uint group, uint binding, RhiTextureHandle texture, bool writable = false) { }
        public void SetShaderSampler(uint group, uint binding, RhiBindingSamplerType sampler) { }
        public void SetRootConstants(uint rootSlot, ReadOnlySpan<uint> values) { }
        public void SetConstantBuffer(uint rootSlot, RhiBufferHandle buffer, ulong offsetBytes = 0) { }
        public void SetShaderResourceBuffer(uint rootSlot, RhiBufferHandle buffer, ulong offsetBytes = 0) { }
        public void SetUnorderedAccessBuffer(uint rootSlot, RhiBufferHandle buffer, ulong offsetBytes = 0) { }
        public void SetTexture(uint slot, RhiTextureHandle texture) { }
        public void SetVertexBuffer(uint slot, RhiBufferHandle buffer, uint strideBytes, uint offsetBytes = 0) { }
        public void SetIndexBuffer(RhiBufferHandle buffer, RhiFormat format = RhiFormat.R32_UInt, uint offsetBytes = 0) { }
        public void DrawIndexedInstanced(uint indexCount, uint instanceCount = 1, uint startIndex = 0, int baseVertex = 0, uint startInstance = 0) { }
        public void DrawInstanced(uint vertexCount, uint instanceCount = 1, uint startVertex = 0, uint startInstance = 0) => DrawCount++;
        public void DrawIndexedIndirect(RhiBufferHandle argsBuffer, uint maxCommandCount, uint argsOffsetBytes = 0) { }
        public void DrawIndirect(RhiBufferHandle argsBuffer, uint maxCommandCount = 1, uint argsOffsetBytes = 0) { }
        public void Dispatch(uint groupCountX, uint groupCountY, uint groupCountZ) => DispatchCount++;
        public void DispatchIndirect(RhiBufferHandle argsBuffer, uint argsOffsetBytes = 0) { }
        public void CopyBuffer(RhiBufferHandle dst, ulong dstOffset, RhiBufferHandle src, ulong srcOffset, ulong sizeBytes) { }
        public void CopyTexture(RhiTextureHandle dst, RhiTextureHandle src) { }
        public void CopyTextureRegion(RhiTextureHandle dst, uint dstX, uint dstY, RhiTextureHandle src, uint srcX, uint srcY, uint width, uint height) { }
    }
}
