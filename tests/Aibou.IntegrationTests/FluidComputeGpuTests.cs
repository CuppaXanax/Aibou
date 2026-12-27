using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Core.Math;
using Aibou.Core.Hosting;
using Aibou.Rendering;
using Aibou.GameTest.Rendering;
using Aibou.Rendering.Shaders;
using Aibou.RHI;
using Aibou.RHI.D3D12;
using Aibou.RHI.Vulkan;
using Aibou.Shaders;
using Aibou.VFX;
using Xunit;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
[Collection("AllocationGate")]
public sealed class FluidComputeGpuTests
{
    private const int GridSize = 128;
    private const uint RenderWidth = 320;
    private const uint RenderHeight = 320;

    [Fact]
    public void StandardRendererStepsRegisteredGpuFluidOncePerFrame()
    {
        var pass = new VFXRenderPass();
        using var host = MaterialShaderE2ETests.CreateWarpHost(options => options.UseVFX(pass));
        host.Start();
        var device = host.Services.GetRequiredService<IRHIDevice>();
        var compiler = new DxcShaderCompiler();
        var pipelines = new VFXFluidPipelines
        {
            Splat = ShaderPipelineFactory.CreateCompute(device, compiler, VFXFluidShaders.Splat, VFXFluidShaders.SplatPass),
            RippleStep = ShaderPipelineFactory.CreateCompute(device, compiler, VFXFluidShaders.RippleStep, VFXFluidShaders.RippleStepPass)
        };
        using var fluid = new GpuVFXFluid(device, VFXFluidBuilder.Ripples(16, 16).Build());
        try
        {
            pass.AddFluid(fluid, pipelines);
            host.RunFrames(2);
            Assert.Equal(2, fluid.StepCount);
            Assert.Contains(pass, host.Services.GetRequiredService<RendererSubsystem>().RenderGraphPasses);
        }
        finally
        {
            device.WaitIdle();
            device.DestroyPipeline(pipelines.RippleStep);
            device.DestroyPipeline(pipelines.Splat);
        }
    }

    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void SmokePlumeRisesWithBuoyancyAndDivergenceFreeProjection(string backend)
    {
        RunBackendTest(backend, (device, pipelines) =>
        {
            var descriptor = VFXFluidBuilder.Smoke(GridSize, GridSize)
                .Boundary(VFXFluidBoundary.OpenTop)
                .Dissipation(velocity: 0.15f, field: 0.2f, temperature: 0.35f)
                .Buoyancy(thermalLift: 24f, gravity: 1f)
                .Vorticity(2.0f)
                .PressureIterations(24)
                .Emit(VFXFluidEmitter.SmokeNozzle(
                    new Vector3(0.5f, 0.12f, 0.5f),
                    radius: 0.065f,
                    velocity: new Vector3(4f, 45f, 0f),
                    tint: new Vector3(0.88f, 0.90f, 0.95f),
                    temperature: 1.5f,
                    strength: 6.0f))
                .Build();

            using var fluid = new GpuVFXFluid(device, descriptor);
            Float4[] field = new Float4[descriptor.CellCount];
            Float4[] velocity = new Float4[descriptor.CellCount];
            byte[] rgba = ExecuteFluidAndReadback(device, fluid, pipelines, steps: 45, field, velocity);

            AssertAllFinite(field);
            AssertAllFinite(velocity);

            // Verify smoke density rose significantly above the nozzle (y = 0.12 * 128 ~= 15).
            double weightedY = 0;
            double totalDensity = 0;
            double upperDensity = 0;
            float maxVy = 0f;
            for (int y = 0; y < GridSize; y++)
            {
                for (int x = 0; x < GridSize; x++)
                {
                    int idx = x + y * GridSize;
                    float d = (field[idx].x + field[idx].y + field[idx].z) / 3f;
                    totalDensity += d;
                    weightedY += d * y;
                    if (y >= GridSize / 4)
                    {
                        upperDensity += d;
                    }
                    if (velocity[idx].y > maxVy)
                    {
                        maxVy = velocity[idx].y;
                    }
                }
            }

            Assert.True(totalDensity > 25.0, $"Expected visible smoke plume density, got {totalDensity:F3}.");
            Assert.True(upperDensity > 5.0, $"Expected smoke to rise above lower quarter, got {upperDensity:F3}.");
            double centerOfMassY = weightedY / totalDensity;
            Assert.True(centerOfMassY > 24.0, $"Expected plume center-of-mass Y > 24, got {centerOfMassY:F2}.");
            Assert.True(maxVy > 5.0f, $"Expected upward plume velocity > 5, got {maxVy:F2}.");

            // Verify pressure projection reduced interior divergence well below velocity scale.
            double meanAbsDiv = ComputeMeanInteriorDivergence(velocity, GridSize, GridSize);
            Assert.True(meanAbsDiv < 0.75, $"Expected low projected divergence, got {meanAbsDiv:F4}.");

            AssertRenderedPixels(rgba, minLitPixels: 2500);
            SaveCaptureIfRequested(rgba, $"fluid-smoke-{backend}.png");
        });
    }

    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void InkJetsSwirlAndMixColorChannels(string backend)
    {
        RunBackendTest(backend, (device, pipelines) =>
        {
            var descriptor = VFXFluidBuilder.Ink(GridSize, GridSize)
                .Boundary(VFXFluidBoundary.Closed)
                .Dissipation(velocity: 0.1f, field: 0.05f)
                .Vorticity(2.8f)
                .PressureIterations(24)
                .Emit(VFXFluidEmitter.InkJet(
                    new Vector3(0.22f, 0.44f, 0.5f),
                    radius: 0.055f,
                    velocity: new Vector3(55f, 12f, 0f),
                    color: new Vector3(0.05f, 0.92f, 1.0f),
                    density: 1.0f,
                    strength: 5.0f))
                .Emit(VFXFluidEmitter.InkJet(
                    new Vector3(0.78f, 0.56f, 0.5f),
                    radius: 0.055f,
                    velocity: new Vector3(-55f, -12f, 0f),
                    color: new Vector3(1.0f, 0.12f, 0.65f),
                    density: 1.0f,
                    strength: 5.0f))
                .Build();

            using var fluid = new GpuVFXFluid(device, descriptor);
            Float4[] field = new Float4[descriptor.CellCount];
            byte[] rgba = ExecuteFluidAndReadback(device, fluid, pipelines, steps: 50, field, velocityReadback: null);

            AssertAllFinite(field);

            int cyanCells = 0;
            int magentaCells = 0;
            int mixedCells = 0;
            for (int i = 0; i < field.Length; i++)
            {
                bool hasRed = field[i].x > 0.12f;
                bool hasGreen = field[i].y > 0.12f;
                if (hasGreen && !hasRed)
                {
                    cyanCells++;
                }
                if (hasRed && !hasGreen)
                {
                    magentaCells++;
                }
                if (hasRed && hasGreen)
                {
                    mixedCells++;
                }
            }

            Assert.True(cyanCells > 100, $"Expected cyan ink plume, got {cyanCells} cells.");
            Assert.True(magentaCells > 100, $"Expected magenta ink plume, got {magentaCells} cells.");
            Assert.True(mixedCells > 20, $"Expected colliding ink jets to mix, got {mixedCells} mixed cells.");

            AssertRenderedPixels(rgba, minLitPixels: 4000);
            SaveCaptureIfRequested(rgba, $"fluid-ink-{backend}.png");
        });
    }

    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void FireCombustionHeatsPlumeAndProducesRisingSmoke(string backend)
    {
        RunBackendTest(backend, (device, pipelines) =>
        {
            var descriptor = VFXFluidBuilder.Fire(GridSize, GridSize)
                .Boundary(VFXFluidBoundary.OpenTop)
                .Dissipation(velocity: 0.18f, field: 0.45f, temperature: 0.9f)
                .Buoyancy(thermalLift: 36f, gravity: 0.8f)
                .Vorticity(3.0f)
                .PressureIterations(20)
                .Combustion(burnRate: 2.5f, ignitionTemperature: 0.2f, smokeYield: 0.85f, coolingRate: 1.2f)
                .Emit(VFXFluidEmitter.FireBurner(
                    new Vector3(0.5f, 0.10f, 0.5f),
                    radius: 0.075f,
                    velocity: new Vector3(0f, 40f, 0f),
                    fuel: 1.1f,
                    temperature: 1.8f,
                    smoke: 0.2f,
                    strength: 7.0f))
                .Build();

            using var fluid = new GpuVFXFluid(device, descriptor);
            Float4[] field = new Float4[descriptor.CellCount];
            byte[] rgba = ExecuteFluidAndReadback(device, fluid, pipelines, steps: 45, field, velocityReadback: null);

            AssertAllFinite(field);

            float maxTemp = 0f;
            double lowerTempSum = 0;
            double upperTempSum = 0;
            double risingSmokeSum = 0;
            for (int y = 0; y < GridSize; y++)
            {
                for (int x = 0; x < GridSize; x++)
                {
                    Float4 c = field[x + y * GridSize];
                    if (c.y > maxTemp)
                    {
                        maxTemp = c.y;
                    }
                    if (y < GridSize / 3)
                    {
                        lowerTempSum += c.y;
                    }
                    else
                    {
                        upperTempSum += c.y;
                        risingSmokeSum += c.z;
                    }
                }
            }

            Assert.True(maxTemp > 0.75f, $"Expected hot fire core temperature > 0.75, got {maxTemp:F3}.");
            Assert.True(lowerTempSum > upperTempSum, $"Expected fire to cool as it rises (lower={lowerTempSum:F2}, upper={upperTempSum:F2}).");
            Assert.True(risingSmokeSum > 2.0, $"Expected combustion to produce rising smoke, got {risingSmokeSum:F3}.");

            AssertRenderedPixels(rgba, minLitPixels: 2500);
            SaveCaptureIfRequested(rgba, $"fluid-fire-{backend}.png");
        });
    }

    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void RipplesPropagateRadiallyWithWaveInterference(string backend)
    {
        RunBackendTest(backend, (device, pipelines) =>
        {
            var descriptor = VFXFluidBuilder.Ripples(GridSize, GridSize)
                .Boundary(VFXFluidBoundary.Closed)
                .Wave(speed: 36f, damping: 0.992f)
                .Build();

            using var fluid = new GpuVFXFluid(device, descriptor);
            fluid.AddImpulse(VFXFluidEmitter.RippleDrop(new Vector2(0.36f, 0.48f), radius: 0.035f, amplitude: 1.4f));
            fluid.AddImpulse(VFXFluidEmitter.RippleDrop(new Vector2(0.64f, 0.52f), radius: 0.035f, amplitude: 1.4f));

            Float4[] field = new Float4[descriptor.CellCount];
            byte[] rgba = ExecuteFluidAndReadback(device, fluid, pipelines, steps: 28, field, velocityReadback: null);

            AssertAllFinite(field);

            // Verify wave rings propagated outward and produced measurable surface slopes (dh/dx, dh/dy).
            int activeWaveCells = 0;
            float maxSlope = 0f;
            float maxAbsHeight = 0f;
            for (int y = 0; y < GridSize; y++)
            {
                for (int x = 0; x < GridSize; x++)
                {
                    Float4 c = field[x + y * GridSize];
                    float absH = MathF.Abs(c.x);
                    if (absH > maxAbsHeight)
                    {
                        maxAbsHeight = absH;
                    }
                    float slope = MathF.Sqrt(c.z * c.z + c.w * c.w);
                    if (slope > maxSlope)
                    {
                        maxSlope = slope;
                    }
                    if (absH > 0.02f)
                    {
                        activeWaveCells++;
                    }
                }
            }

            Assert.True(maxAbsHeight > 0.05f && maxAbsHeight <= 4.0f, $"Expected stable wave height in (0.05, 4], got {maxAbsHeight:F4}.");
            Assert.True(activeWaveCells > 400, $"Expected propagated radial wave fronts (>400 cells), got {activeWaveCells}.");
            Assert.True(maxSlope > 0.02f, $"Expected non-zero surface gradient for specular ripples, got {maxSlope:F4}.");

            AssertRenderedPixels(rgba, minLitPixels: 5000);
            SaveCaptureIfRequested(rgba, $"fluid-ripples-{backend}.png");
        });
    }

    private static void RunBackendTest(string backend, Action<IRHIDevice, VFXFluidPipelines> body)
    {
        var probe = PrismGpuFixture.ProbeBackend(backend);
        if (!probe.Available)
        {
            throw Xunit.Sdk.SkipException.ForSkip(probe.Detail);
        }

        using IRHIDevice device = backend == "vulkan"
            ? new VulkanRHIDevice(new VulkanRHIOptions { InitialWidth = RenderWidth, InitialHeight = RenderHeight, EnableValidation = true })
            : new D3D12RHIDevice(new D3D12RHIOptions { InitialWidth = RenderWidth, InitialHeight = RenderHeight });
        IShaderCompiler compiler = backend == "vulkan" ? new SpirvDxcShaderCompiler() : new DxcShaderCompiler();

        var pipelines = new VFXFluidPipelines
        {
            Splat = ShaderPipelineFactory.CreateCompute(device, compiler, VFXFluidShaders.Splat, VFXFluidShaders.SplatPass),
            AdvectVelocity = ShaderPipelineFactory.CreateCompute(device, compiler, VFXFluidShaders.AdvectVelocity, VFXFluidShaders.AdvectVelocityPass),
            Divergence = ShaderPipelineFactory.CreateCompute(device, compiler, VFXFluidShaders.Divergence, VFXFluidShaders.DivergencePass),
            PressureJacobi = ShaderPipelineFactory.CreateCompute(device, compiler, VFXFluidShaders.PressureJacobi, VFXFluidShaders.PressureJacobiPass),
            Project = ShaderPipelineFactory.CreateCompute(device, compiler, VFXFluidShaders.Project, VFXFluidShaders.ProjectPass),
            AdvectField = ShaderPipelineFactory.CreateCompute(device, compiler, VFXFluidShaders.AdvectField, VFXFluidShaders.AdvectFieldPass),
            RippleStep = ShaderPipelineFactory.CreateCompute(device, compiler, VFXFluidShaders.RippleStep, VFXFluidShaders.RippleStepPass),
            Display = ShaderPipelineFactory.CreateGraphics(device, compiler, VFXFluidShaders.Display, VFXFluidShaders.DisplayPass,
                state => state with
                {
                    ColorTargetFormats = [device.BackBufferFormat],
                    CullMode = RHICullMode.None,
                    DepthMode = RHIDepthMode.Disabled,
                    BlendMode = RHIBlendMode.Opaque
                })
        };

        try
        {
            body(device, pipelines);
            if (device is VulkanRHIDevice vk)
            {
                Assert.True(vk.ValidationErrorCount == 0, string.Join(Environment.NewLine, vk.ValidationMessages));
            }
        }
        finally
        {
            device.WaitIdle();
            device.DestroyPipeline(pipelines.Display);
            device.DestroyPipeline(pipelines.RippleStep);
            device.DestroyPipeline(pipelines.AdvectField);
            device.DestroyPipeline(pipelines.Project);
            device.DestroyPipeline(pipelines.PressureJacobi);
            device.DestroyPipeline(pipelines.Divergence);
            device.DestroyPipeline(pipelines.AdvectVelocity);
            device.DestroyPipeline(pipelines.Splat);
        }
    }

    private static byte[] ExecuteFluidAndReadback(
        IRHIDevice device,
        GpuVFXFluid fluid,
        in VFXFluidPipelines pipelines,
        int steps,
        Float4[] fieldReadback,
        Float4[]? velocityReadback)
    {
        ulong bytes = (ulong)fieldReadback.Length * 16UL;
        var fieldReadbackBuf = device.CreateBuffer(new RHIBufferDesc(bytes, RHIBufferUsage.CopyDst, RHIHeapType.Readback));
        var velReadbackBuf = velocityReadback is not null
            ? device.CreateBuffer(new RHIBufferDesc(bytes, RHIBufferUsage.CopyDst, RHIHeapType.Readback))
            : default;

        try
        {
            device.BeginFrame();
            var target = device.GetBackBufferTexture();
            var cmd = device.AcquireCommandList();

            for (int i = 0; i < steps; i++)
            {
                fluid.Step(cmd, in pipelines);
            }

            // Copy final field grid to host readback buffer.
            cmd.ResourceBarrier([RHIResourceBarrier.Transition(fluid.Field.Current, RHIResourceState.ShaderResource, RHIResourceState.CopySource)]);
            cmd.CopyBuffer(fieldReadbackBuf, 0, fluid.Field.Current, 0, bytes);
            cmd.BarrierBufferForHostRead(fieldReadbackBuf);
            cmd.ResourceBarrier([RHIResourceBarrier.Transition(fluid.Field.Current, RHIResourceState.CopySource, RHIResourceState.ShaderResource)]);

            if (velocityReadback is not null && fluid.Velocity is not null)
            {
                cmd.ResourceBarrier([RHIResourceBarrier.Transition(fluid.Velocity.Current, RHIResourceState.ShaderResource, RHIResourceState.CopySource)]);
                cmd.CopyBuffer(velReadbackBuf, 0, fluid.Velocity.Current, 0, bytes);
                cmd.BarrierBufferForHostRead(velReadbackBuf);
                cmd.ResourceBarrier([RHIResourceBarrier.Transition(fluid.Velocity.Current, RHIResourceState.CopySource, RHIResourceState.ShaderResource)]);
            }

            // Render visual fluid slice to backbuffer for verification and optional creative capture PNG.
            cmd.SetRenderTargets([target]);
            cmd.ClearRenderTarget(target, new Color4(0, 0, 0));
            cmd.SetViewport(new RHIViewport(0, 0, RenderWidth, RenderHeight));
            cmd.SetScissor(new RHIScissorRect(0, 0, (int)RenderWidth, (int)RenderHeight));
            fluid.Draw(cmd, pipelines.Display, gain: fluid.Kind == VFXFluidKind.Ripples ? 2.5f : 1.25f);

            device.Submit(cmd);
            device.EndFrame();
            device.WaitIdle();

            Assert.True(device.TryCopyReadbackBuffer(fieldReadbackBuf, MemoryMarshal.AsBytes(fieldReadback.AsSpan())));
            if (velocityReadback is not null)
            {
                Assert.True(device.TryCopyReadbackBuffer(velReadbackBuf, MemoryMarshal.AsBytes(velocityReadback.AsSpan())));
            }

            byte[] rgba = new byte[RenderWidth * RenderHeight * 4];
            Assert.True(device.TryReadbackTexture2D(target, rgba, out _, out _));
            return rgba;
        }
        finally
        {
            device.WaitIdle();
            if (velReadbackBuf.IsValid)
            {
                device.DestroyBuffer(velReadbackBuf);
            }
            device.DestroyBuffer(fieldReadbackBuf);
        }
    }

    private static double ComputeMeanInteriorDivergence(Float4[] velocity, int width, int height)
    {
        double sum = 0;
        int count = 0;
        for (int y = 2; y < height - 2; y++)
        {
            for (int x = 2; x < width - 2; x++)
            {
                float vR = velocity[(x + 1) + y * width].x;
                float vL = velocity[(x - 1) + y * width].x;
                float vU = velocity[x + (y + 1) * width].y;
                float vD = velocity[x + (y - 1) * width].y;
                sum += Math.Abs(0.5 * ((vR - vL) + (vU - vD)));
                count++;
            }
        }
        return count > 0 ? sum / count : 0.0;
    }

    private static void AssertAllFinite(ReadOnlySpan<Float4> cells)
    {
        for (int i = 0; i < cells.Length; i++)
        {
            Assert.True(
                float.IsFinite(cells[i].x) &&
                float.IsFinite(cells[i].y) &&
                float.IsFinite(cells[i].z) &&
                float.IsFinite(cells[i].w),
                $"Non-finite fluid cell at index {i}.");
        }
    }

    private static void AssertRenderedPixels(byte[] rgba, int minLitPixels)
    {
        int lit = 0;
        for (int i = 0; i < rgba.Length; i += 4)
        {
            if (Math.Max(rgba[i], Math.Max(rgba[i + 1], rgba[i + 2])) > 36)
            {
                lit++;
            }
        }
        Assert.True(lit >= minLitPixels, $"Expected at least {minLitPixels} lit pixels, got {lit}.");
    }

    private static void SaveCaptureIfRequested(byte[] rgba, string fileName)
    {
        if (Environment.GetEnvironmentVariable("AIBOU_CREATIVE_CAPTURES") is { Length: > 0 } directory)
        {
            Directory.CreateDirectory(directory);
            new GameTestFrameCapture(RenderWidth, RenderHeight, rgba).SavePng(Path.Combine(directory, fileName));
        }
    }
}
