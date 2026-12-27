using Aibou.Core.Math;
using Aibou.RHI;
using Aibou.RHI.D3D12;
using Aibou.RHI.Vulkan;
using Aibou.RHI.WebGpu;
using Xunit;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
public sealed class RHIRgba16FloatReadbackTests
{
    private const uint Width = 35;
    private const uint Height = 3;
    private static readonly Color4 ClearColor = new(1.5f, -0.5f, 2.0f, 0.25f);

    [Fact]
    public void D3D12ReadbackPreservesHalfValuesAndTextureState()
    {
        using var device = new D3D12RHIDevice(new D3D12RHIOptions());
        VerifyReadback(device);
    }

    [Fact]
    public void VulkanReadbackPreservesHalfValuesAndTextureState()
    {
        if (!VulkanTestEnvironment.HasVulkanRuntimeAndSpirvDxc)
        {
            return;
        }

        using var device = new VulkanRHIDevice(new VulkanRHIOptions());
        VerifyReadback(device);
    }

    [Fact]
    public void WebGpuExplicitlyDoesNotSupportRgba16FloatReadback()
    {
        using var device = new WebGpuRHIDevice(new WebGpuRHIOptions { Bridge = new NullWebGpuBridge(), InitialWidth = Width, InitialHeight = Height });
        Span<Half> destination = stackalloc Half[4];

        Assert.False(device.TryReadbackRgba16Float(device.GetBackBufferTexture(), destination, out uint width, out uint height));
        Assert.Equal(Width, width);
        Assert.Equal(Height, height);
    }

    private static void VerifyReadback(IRHIDevice device)
    {
        RHITextureHandle target = device.CreateTexture(new RHITextureDesc(
            Width,
            Height,
            RHIFormat.R16G16B16A16_Float,
            RHITextureUsage.RenderTarget | RHITextureUsage.ShaderResource | RHITextureUsage.CopySrc));
        RHITextureHandle withoutCopySource = device.CreateTexture(new RHITextureDesc(
            Width,
            Height,
            RHIFormat.R16G16B16A16_Float,
            RHITextureUsage.RenderTarget));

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
            commands.ResourceBarrier([RHIResourceBarrier.Transition(
                target,
                RHIResourceState.RenderTarget,
                RHIResourceState.ShaderResource)]);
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
