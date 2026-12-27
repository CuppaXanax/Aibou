using System.Numerics;
using Aibou.Core.Math;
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
public sealed class VFXDiagnosticsGpuTests
{
    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void DrawsGridOccupancyAndEventOverflowsFromGpuBuffers(string backend)
    {
        var probe = PrismGpuFixture.ProbeBackend(backend);
        if (!probe.Available)
        {
            throw Xunit.Sdk.SkipException.ForSkip(probe.Detail);
        }

        const uint width = 256;
        const uint height = 192;
        using IRHIDevice device = backend == "vulkan"
            ? new VulkanRHIDevice(new VulkanRHIOptions { InitialWidth = width, InitialHeight = height, EnableValidation = true })
            : new D3D12RHIDevice(new D3D12RHIOptions { InitialWidth = width, InitialHeight = height });
        IShaderCompiler compiler = backend == "vulkan" ? new SpirvDxcShaderCompiler() : new DxcShaderCompiler();
        var background = ShaderPipelineFactory.CreateGraphics(device, compiler,
            VFXShaders.DiagnosticsBackground, VFXShaders.DiagnosticsBackgroundPass,
            state => state with
            {
                ColorTargetFormats = [device.BackBufferFormat],
                CullMode = RHICullMode.None,
                DepthMode = RHIDepthMode.Disabled
            });
        var particleOverlay = ShaderPipelineFactory.CreateGraphics(device, compiler,
            VFXShaders.DiagnosticsParticles, VFXShaders.DiagnosticsParticlesPass,
            state => state with
            {
                ColorTargetFormats = [device.BackBufferFormat],
                CullMode = RHICullMode.None,
                DepthMode = RHIDepthMode.Disabled,
                BlendMode = RHIBlendMode.PremultipliedAlpha
            });

        var gridData = new Float4[4 * 4 * 2];
        gridData[(1 * 4 + 3) * 4] = new Float4(-1f, 1f, -1f, 0f);
        var initialParticles = new[]
        {
            new VFXParticle
            {
                Position = new Vector3(1f, 1f, 1f), Lifetime = 2f, Age = 0.2f,
                Color = Vector4.One, Alive = 1
            },
            new VFXParticle
            {
                Position = new Vector3(2f, 2f, 0f), Lifetime = 2f, Color = Vector4.One, Alive = 1
            },
            new VFXParticle
            {
                Position = new Vector3(3f, 0f, 1f), Lifetime = 2f, Color = Vector4.One, Alive = 0
            }
        };
        using var parents = new GpuParticlePool(device, Enumerable.Repeat(
            new VFXParticle { Alive = 1, Lifetime = 0.01f, Position = new Vector3(3, 0, 1) }, 9).ToArray());
        using var pool = new GpuParticlePool(device, initialParticles);
        var pipelines = GpuParticleEventPipelines.Bind((m, p) => ShaderPipelineFactory.CreateCompute(device, compiler, m, p));
        var simulate = ShaderPipelineFactory.CreateCompute(device, compiler, EventParentStep.Module, EventParentStep.Pass);
        using var router = parents.CreateEventRouter().Budget(maxEvents: 8, maxSpawns: 16)
            .On(VFXParticleEventKind.Death, pool, route => route.Count(1).Lifetime(1, 1))
            .Build(device, pipelines);
        RHIBufferHandle grid = device.CreateBuffer(new RHIBufferDesc(
            (ulong)gridData.Length * 16, RHIBufferUsage.ShaderResource | RHIBufferUsage.CopyDst,
            RHIHeapType.Default, 16, "VFX diagnostics grid"));
        try
        {
            device.UploadBufferData(grid, gridData);
            device.BeginFrame();
            RHITextureHandle target = device.GetBackBufferTexture();
            IRHICommandList commands = device.AcquireCommandList();
            var frame = new VFXFrame { DeltaTime = 0.05f };
            router.Step(commands, c => parents.Dispatch(c, simulate, frame), frame, captureBeforeSim: true);
            commands.ResourceBarrier([RHIResourceBarrier.Transition(grid, RHIResourceState.Common, RHIResourceState.ShaderResource)]);
            commands.SetRenderTargets([target]);
            commands.ClearRenderTarget(target, new Color4(0, 0, 0));
            commands.SetViewport(new RHIViewport(0, 0, width, height));
            commands.SetScissor(new RHIScissorRect(0, 0, (int)width, (int)height));
            VFXDiagnosticsGpu.Draw(commands, background, particleOverlay, grid, pool.Buffer, router.Counters,
                new VFXDiagnosticsGpuView(
                    width, height, 4, 4, 2, 1, pool.Count,
                    Vector3.Zero, 1f, 1f, 8, 16));
            device.Submit(commands);
            device.EndFrame();
            device.WaitIdle();

            byte[] rgba = new byte[width * height * 4];
            Assert.True(device.TryReadbackTexture2D(target, rgba, out _, out _));

            int vividGridPixels = 0;
            int orangeParticlePixels = 0;
            int eventOverflowPixels = 0;
            for (uint y = 0; y < height; y++)
            {
                for (uint x = 0; x < width; x++)
                {
                    int pixel = checked((int)((y * width + x) * 4));
                    byte r = rgba[pixel];
                    byte g = rgba[pixel + 1];
                    byte b = rgba[pixel + 2];
                    if (x < width * 3 / 4 && g > 160 && g > r + 100 && g > b + 100)
                    {
                        vividGridPixels++;
                    }
                    if (x < width * 3 / 4 && r > g + 10 && g > b + 40)
                    {
                        orangeParticlePixels++;
                    }
                    if (x >= width * 3 / 4 && y >= height / 4 && y < height / 2 && r > 180 && g < 130 && b < 130)
                    {
                        eventOverflowPixels++;
                    }
                }
            }
            Assert.InRange(vividGridPixels, 500, 4000);
            Assert.InRange(orangeParticlePixels, 8, 500);
            // One dropped event out of eight: about six pixels across the 48-pixel row.
            Assert.InRange(eventOverflowPixels, 240, 340);

            if (Environment.GetEnvironmentVariable("AIBOU_CREATIVE_CAPTURES") is { Length: > 0 } directory)
            {
                Directory.CreateDirectory(directory);
                new GameTestFrameCapture(width, height, rgba)
                    .SavePng(Path.Combine(directory, $"vfx-diagnostics-{backend}.png"));
            }
            if (device is VulkanRHIDevice vk)
            {
                Assert.True(vk.ValidationErrorCount == 0, string.Join(Environment.NewLine, vk.ValidationMessages));
            }
        }
        finally
        {
            device.WaitIdle();
            device.DestroyPipeline(simulate);
            pipelines.Destroy(device);
            device.DestroyBuffer(grid);
            device.DestroyPipeline(particleOverlay);
            device.DestroyPipeline(background);
        }
    }
}
