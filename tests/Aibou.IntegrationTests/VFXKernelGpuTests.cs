using System.Numerics;
using System.Runtime.InteropServices;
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
public sealed class VFXKernelGpuTests
{
    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void GeneratedBirthAndVortexMatchCpuAndDrawResidentSprites(string backend)
    {
        var probe = PrismGpuFixture.ProbeBackend(backend);
        if (!probe.Available)
        {
            throw Xunit.Sdk.SkipException.ForSkip(probe.Detail);
        }
        const uint width = 320, height = 320;
        using IRHIDevice device = backend == "vulkan"
            ? new VulkanRHIDevice(new VulkanRHIOptions { InitialWidth = width, InitialHeight = height, EnableValidation = true })
            : new D3D12RHIDevice(new D3D12RHIOptions { InitialWidth = width, InitialHeight = height });
        IShaderCompiler compiler = backend == "vulkan" ? new SpirvDxcShaderCompiler() : new DxcShaderCompiler();
        var particles = new VFXParticle[257];
        particles[0] = new VFXParticle { Alive = 1, Lifetime = 0.01f, Size = 80f, Color = Vector4.One };
        using var pool = new GpuParticlePool(device, particles);
        var vortex = VFXShaders.VortexKernel;
        var birth = ShaderPipelineFactory.CreateCompute(device, compiler, SparkBirth.Module, SparkBirth.Pass);
        var swirl = ShaderPipelineFactory.CreateCompute(device, compiler, vortex.Module, vortex.Program);
        var sprites = ShaderPipelineFactory.CreateGraphics(device, compiler, VFXShaders.Sprites, VFXShaders.SpritePass,
            state => state with
            {
                ColorTargetFormats = [device.BackBufferFormat], CullMode = RHICullMode.None,
                DepthMode = RHIDepthMode.Disabled, BlendMode = RHIBlendMode.PremultipliedAlpha
            });
        ulong bytes = pool.Count * 64UL;
        var readback = device.CreateBuffer(new RHIBufferDesc(bytes, RHIBufferUsage.CopyDst, RHIHeapType.Readback));
        try
        {
            var frame = new VFXFrame
            {
                DeltaTime = 0.16f, Seed = 4, Time = 0.25f,
                Control0 = new Float4(0.02f, 0.03f, 0.5f, 1f), Control1 = new Float4(3f, 0.4f, 0f, 0f)
            };
            var stack = new VFXKernelStack()
                .Then(SparkBirth.Kernel)
                .Then(vortex, substeps: 4, controls: static (input, step) =>
                {
                    input.Control1.x += 0.25f * (step + 1);
                    return input;
                })
                .Bind(kernel => kernel == vortex ? swirl : birth);
            device.BeginFrame();
            var target = device.GetBackBufferTexture();
            var cmd = device.AcquireCommandList();
            stack.Dispatch(cmd, pool, frame);
            stack.Run(particles, frame);
            Assert.Equal(0.16f, particles[1].Age, 5);
            cmd.ResourceBarrier([RHIResourceBarrier.Transition(pool.Buffer, RHIResourceState.ShaderResource, RHIResourceState.CopySource)]);
            cmd.CopyBuffer(readback, 0, pool.Buffer, 0, bytes);
            cmd.BarrierBufferForHostRead(readback);
            cmd.ResourceBarrier([RHIResourceBarrier.Transition(pool.Buffer, RHIResourceState.CopySource, RHIResourceState.ShaderResource)]);
            cmd.SetRenderTargets([target]);
            cmd.ClearRenderTarget(target, new Color4(0, 0, 0));
            cmd.SetViewport(new RHIViewport(0, 0, width, height));
            cmd.SetScissor(new RHIScissorRect(0, 0, (int)width, (int)height));
            pool.DrawSprites(cmd, sprites, Matrix4x4.Identity, width, height, 2f);
            device.Submit(cmd);
            device.EndFrame();
            device.WaitIdle();
            var actual = new VFXParticle[particles.Length];
            Assert.True(device.TryCopyReadbackBuffer(readback, MemoryMarshal.AsBytes(actual.AsSpan())));
            Assert.Equal(255, actual.Count(p => p.Alive != 0));
            for (int i = 0; i < particles.Length; i++)
            {
                Assert.Equal(particles[i].Alive, actual[i].Alive);
                Assert.InRange(Vector3.Distance(particles[i].Position, actual[i].Position), 0, 0.0001f);
                Assert.InRange(Vector3.Distance(particles[i].Velocity, actual[i].Velocity), 0, 0.0001f);
                Assert.InRange(Vector4.Distance(particles[i].Color, actual[i].Color), 0, 0.0001f);
                Assert.Equal(particles[i].Age, actual[i].Age, 5);
                Assert.Equal(particles[i].Rotation, actual[i].Rotation, 5);
                Assert.Equal(particles[i].Size, actual[i].Size, 5);
            }
            byte[] rgba = new byte[width * height * 4];
            Assert.True(device.TryReadbackTexture2D(target, rgba, out _, out _));
            int lit = 0;
            for (int i = 0; i < rgba.Length; i += 4)
            {
                if (Math.Max(rgba[i], rgba[i + 2]) > 32)
                {
                    lit++;
                }
            }
            Assert.InRange(lit, 3000, 40000);
            if (Environment.GetEnvironmentVariable("AIBOU_CREATIVE_CAPTURES") is { Length: > 0 } directory)
            {
                Directory.CreateDirectory(directory);
                new GameTestFrameCapture(width, height, rgba).SavePng(Path.Combine(directory, $"vfx-{backend}.png"));
            }
            if (device is VulkanRHIDevice vk)
            {
                Assert.True(vk.ValidationErrorCount == 0, string.Join(Environment.NewLine, vk.ValidationMessages));
            }
        }
        finally
        {
            device.WaitIdle();
            device.DestroyBuffer(readback);
            device.DestroyPipeline(sprites);
            device.DestroyPipeline(swirl);
            device.DestroyPipeline(birth);
        }
    }
}
