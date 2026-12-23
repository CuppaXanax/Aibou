using System.Diagnostics;
using Aibou.Drawing;
using Aibou.Drawing.Gpu;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;
using Aibou.Rhi.D3D12;
using Aibou.Rhi.Vulkan;
using Aibou.Shaders;
using Xunit;
using Xunit.Abstractions;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
public sealed class ShaderBindingReadbackTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DrawingDirectTextureBinding_RendersOnNativeBackends(bool vulkan)
    {
        if (vulkan && !VulkanTestEnvironment.HasVulkanRuntimeAndSpirvDxc)
        {
            return;
        }

        using IRhiDevice device = vulkan
            ? new VulkanRhiDevice(new VulkanRhiOptions
            {
                InitialWidth = 16, InitialHeight = 16, EnableValidation = true
            })
            : new D3D12RhiDevice(new D3D12RhiOptions
            {
                InitialWidth = 16, InitialHeight = 16, AdapterPreference = RhiAdapterPreference.Software
            });
        IShaderCompiler compiler = vulkan ? new SpirvDxcShaderCompiler() : new DxcShaderCompiler();
        using GpuDrawingDevice drawing = new(device, compiler);
        using GpuDrawingTarget target = (GpuDrawingTarget)drawing.CreateTarget(16, 16);
        using IDrawingImage source = drawing.CreateImage(
            1, 1, DrawingPixelFormat.Rgba8Unorm, DrawingAlphaMode.Premultiplied, [64, 128, 192, 255]);

        device.BeginFrame();
        using (GpuDrawingCanvas canvas = drawing.BeginDraw(target))
        {
            canvas.FillRect(new DrawingRect(8, 0, 8, 8), DrawingBrush.Solid(DrawingColor.Red));
            canvas.DrawImage(source, new DrawingRect(0, 0, 1, 1), new DrawingRect(0, 0, 8, 8));
        }
        device.EndFrame();
        device.WaitIdle();

        byte[] pixels = new byte[16 * 16 * 4];
        Assert.True(device.TryReadbackTexture2D(target.TextureHandle, pixels, out uint width, out uint height));
        Assert.Equal(16u, width);
        Assert.Equal(16u, height);
        int offset = (4 * 16 + 4) * 4;
        Assert.InRange(pixels[offset], (byte)63, (byte)65);
        Assert.InRange(pixels[offset + 1], (byte)127, (byte)129);
        Assert.InRange(pixels[offset + 2], (byte)191, (byte)193);
        Assert.Equal((byte)255, pixels[offset + 3]);
        offset = (4 * 16 + 12) * 4;
        Assert.InRange(pixels[offset], (byte)254, (byte)255);
        Assert.InRange(pixels[offset + 1], (byte)0, (byte)1);
        Assert.InRange(pixels[offset + 2], (byte)0, (byte)1);
        Assert.Equal((byte)255, pixels[offset + 3]);
        if (device is VulkanRhiDevice vk)
        {
            Assert.True(vk.ValidationErrorCount == 0, string.Join(Environment.NewLine, vk.ValidationMessages));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OversizedGeneratedConstants_PreserveBothDrawsAndLastWord(bool vulkan)
    {
        if (vulkan && !VulkanTestEnvironment.HasVulkanRuntimeAndSpirvDxc)
        {
            return;
        }

        using IRhiDevice device = vulkan
            ? new VulkanRhiDevice(new VulkanRhiOptions { InitialWidth = 32, InitialHeight = 32, EnableValidation = true })
            : new D3D12RhiDevice(new D3D12RhiOptions
            {
                InitialWidth = 32, InitialHeight = 32, AdapterPreference = RhiAdapterPreference.Software
            });
        IShaderCompiler compiler = vulkan ? new SpirvDxcShaderCompiler() : new DxcShaderCompiler();
        var layout = ShaderBindingProbe.Module.CreateShaderLayout(ShaderBindingProbe.Pass);
        Assert.Equal(272u, Assert.Single(layout.Bindings).ByteSize);
        var pipeline = ShaderPipelineFactory.CreateGraphics(device, compiler, ShaderBindingProbe.Module,
            ShaderBindingProbe.Pass, state => state with
            {
                ColorTargetFormats = [device.BackBufferFormat],
                DepthMode = RhiDepthMode.Disabled,
                CullMode = RhiCullMode.None
            });
        try
        {
            var data = new ShaderBindingProbe.Payload
            {
                First = new Float4(0.25f, 0f, 0f, 0f),
                Pad0 = default, PadA = default, Pad1 = default, PadB = default, PadC = default,
                Middle = new Float4(0f, 0.5f, 0f, 0f),
                Last = new Float4(0f, 0f, 0.75f, 1f)
            };
            device.BeginFrame();
            var target = device.GetBackBufferTexture();
            var cmd = device.AcquireCommandList();
            cmd.SetRenderTargets([target]);
            cmd.SetViewport(new RhiViewport(0, 0, 32, 32));
            cmd.SetPipeline(pipeline);
            Assert.Throws<ArgumentException>(() => cmd.SetShaderConstants(0, 0, [1u]));
            cmd.SetScissor(new RhiScissorRect(0, 0, 16, 32));
            ShaderBindingProbe.Bindings.SetData(cmd, in data);
            cmd.DrawInstanced(3);
            cmd.SetScissor(new RhiScissorRect(16, 0, 32, 32));
            data.Last = new Float4(0f, 0f, 0.125f, 1f);
            const int samples = 256;
            long start = Stopwatch.GetTimestamp();
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < samples; i++)
            {
                ShaderBindingProbe.Bindings.SetData(cmd, in data);
            }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            double nanoseconds = Stopwatch.GetElapsedTime(start).TotalNanoseconds / samples;
            output.WriteLine($"{device.BackendName}: {nanoseconds:F1} ns per 272-byte setter, {allocated} B over {samples} calls.");
            Assert.Equal(0, allocated);
            cmd.DrawInstanced(3);
            device.Submit(cmd);
            device.EndFrame();
            device.WaitIdle();
            byte[] pixels = new byte[32 * 32 * 4];
            Assert.True(device.TryReadbackTexture2D(target, pixels, out _, out _));
            foreach (int x in new[] { 8, 24 })
            {
                int offset = (16 * 32 + x) * 4;
                Assert.InRange(pixels[offset], (byte)63, (byte)65);
                Assert.InRange(pixels[offset + 1], (byte)127, (byte)129);
                Assert.Equal(x == 8 ? (byte)191 : (byte)32, pixels[offset + 2]);
                Assert.Equal((byte)255, pixels[offset + 3]);
            }
            if (device is VulkanRhiDevice vk)
            {
                Assert.True(vk.ValidationErrorCount == 0, string.Join(Environment.NewLine, vk.ValidationMessages));
            }
        }
        finally
        {
            device.DestroyPipeline(pipeline);
        }
    }
}
