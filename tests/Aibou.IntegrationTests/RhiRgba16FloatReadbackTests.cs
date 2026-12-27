using Aibou.Core.Math;
using Aibou.Rhi;
using Aibou.Rhi.D3D12;
using Aibou.Rhi.Vulkan;
using Aibou.Rhi.WebGpu;
using Xunit;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
public sealed class RhiRgba16FloatReadbackTests
{
    private const uint Width = 35;
    private const uint Height = 3;
    private static readonly Color4 ClearColor = new(1.5f, -0.5f, 2.0f, 0.25f);

    [Fact]
    public void D3D12ReadbackPreservesHalfValuesAndTextureState()
    {
        using var device = new D3D12RhiDevice(new D3D12RhiOptions());
        VerifyReadback(device);
    }

    [Fact]
    public void VulkanReadbackPreservesHalfValuesAndTextureState()
    {
        if (!VulkanTestEnvironment.HasVulkanRuntimeAndSpirvDxc)
        {
            return;
        }

        using var device = new VulkanRhiDevice(new VulkanRhiOptions());
        VerifyReadback(device);
    }

    [Fact]
    public void WebGpuExplicitlyDoesNotSupportRgba16FloatReadback()
    {
        using var device = new WebGpuRhiDevice(new WebGpuRhiOptions { Bridge = new NullWebGpuBridge(), InitialWidth = Width, InitialHeight = Height });
        Span<Half> destination = stackalloc Half[4];

        Assert.False(device.TryReadbackRgba16Float(device.GetBackBufferTexture(), destination, out uint width, out uint height));
        Assert.Equal(Width, width);
        Assert.Equal(Height, height);
    }

    private static void VerifyReadback(IRhiDevice device)
    {
        RhiTextureHandle target = device.CreateTexture(new RhiTextureDesc(
            Width,
            Height,
            RhiFormat.R16G16B16A16_Float,
            RhiTextureUsage.RenderTarget | RhiTextureUsage.ShaderResource | RhiTextureUsage.CopySrc));
        RhiTextureHandle withoutCopySource = device.CreateTexture(new RhiTextureDesc(
            Width,
            Height,
            RhiFormat.R16G16B16A16_Float,
            RhiTextureUsage.RenderTarget));

        try
        {
            Span<Half> tooSmall = stackalloc Half[4];
            Assert.False(device.TryReadbackRgba16Float(withoutCopySource, tooSmall, out uint unsupportedWidth, out uint unsupportedHeight));
            Assert.Equal(Width, unsupportedWidth);
            Assert.Equal(Height, unsupportedHeight);

            Half[] pixels = new Half[checked((int)(Width * Height * 4))];
            device.BeginFrame();
            var commands = device.AcquireCommandList();
            commands.SetRenderTargets([target]);
            commands.ClearRenderTarget(target, ClearColor);
            commands.ResourceBarrier([RhiResourceBarrier.Transition(
                target,
                RhiResourceState.RenderTarget,
                RhiResourceState.ShaderResource)]);
            device.Submit(commands);
            device.EndFrame();

            Assert.False(device.TryReadbackRgba16Float(target, tooSmall, out uint smallWidth, out uint smallHeight));
            Assert.Equal(Width, smallWidth);
            Assert.Equal(Height, smallHeight);
            Assert.True(device.TryReadbackRgba16Float(target, pixels, out uint readWidth, out uint readHeight));
            Assert.Equal(Width, readWidth);
            Assert.Equal(Height, readHeight);
            for (int index = 0; index < pixels.Length; index += 4)
            {
                Assert.Equal((Half)ClearColor.R, pixels[index]);
                Assert.Equal((Half)ClearColor.G, pixels[index + 1]);
                Assert.Equal((Half)ClearColor.B, pixels[index + 2]);
                Assert.Equal((Half)ClearColor.A, pixels[index + 3]);
            }

            Assert.True(device.TryReadbackRgba16Float(target, pixels, out _, out _));
        }
        finally
        {
            device.DestroyTexture(withoutCopySource);
            device.DestroyTexture(target);
        }
    }
}
