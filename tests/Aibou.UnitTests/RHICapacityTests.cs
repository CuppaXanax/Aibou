using Aibou.RHI;
using Aibou.RHI.D3D12;
using Aibou.RHI.WebGpu;
using Xunit;

namespace Aibou.UnitTests;

public sealed class RHICapacityTests
{
    [Fact]
    public void WebGpuRejectsUnsupportedBindingsBeforeAndDuringRenderPass()
    {
        using var device = new WebGpuRHIDevice(new WebGpuRHIOptions { Bridge = new NullWebGpuBridge() });
        device.BeginFrame();
        var commands = device.AcquireCommandList();
        commands.SetRenderTargets([device.GetBackBufferTexture()]);
        for (int draw = 0; draw < 2; draw++)
        {
            commands.SetTexture(15, default);
            commands.SetShaderResourceBuffer(16, default);
            commands.SetShaderResourceBuffer(17, default);
            commands.SetShaderResourceBuffer(18, default);
            commands.SetConstantBuffer(8, default);
            Assert.Throws<ArgumentOutOfRangeException>(() => commands.SetTexture(16, default));
            Assert.Throws<ArgumentOutOfRangeException>(() => commands.SetShaderResourceBuffer(19, default));
            Assert.Throws<ArgumentOutOfRangeException>(() => commands.SetConstantBuffer(9, default));
            commands.DrawInstanced(3);
        }
        device.Submit(commands);
        device.EndFrame();
    }

    [Fact]
    public void WebGpuRejectsExcessAttachmentsBeforeAllocatingPipelineOrRecording()
    {
        using var device = new WebGpuRHIDevice(new WebGpuRHIOptions { Bridge = new NullWebGpuBridge() });
        Assert.Equal(4, device.Capabilities.MaxColorAttachments);
        var desc = new RHIGraphicsPipelineDesc
        {
            VertexShaderBytecode = default,
            PixelShaderBytecode = default,
            ColorTargetFormats = new RHIFormat[5]
        };
        Assert.Throws<ArgumentOutOfRangeException>(() => device.CreateGraphicsPipeline(desc));
        var pipeline = device.CreateGraphicsPipeline(desc with
        {
            ColorTargetFormats = Enumerable.Repeat(RHIFormat.R8G8B8A8_UNorm, 4).ToArray()
        });
        Assert.True(pipeline.IsValid);
        device.BeginFrame();
        var commands = device.AcquireCommandList();
        commands.SetRenderTargets(new RHITextureHandle[4]);
        Assert.Throws<ArgumentOutOfRangeException>(() => commands.SetRenderTargets(new RHITextureHandle[5]));
        device.Submit(commands);
        device.EndFrame();
        device.DestroyPipeline(pipeline);
    }

    [Fact]
    public void D3D12ResourceGrowthPreservesLiveHandlesAndReusesReleasedSlots()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10))
        {
            return;
        }
        var table = new D3D12ResourceTable<int>(2);
        uint first = table.Allocate();
        Assert.NotEqual(0u, first);
        table[first] = 42;
        uint second = table.Allocate();
        uint third = table.Allocate();
        Assert.NotEqual(first, third);
        Assert.Equal(42, table[first]);
        table.Release(second);
        Assert.Equal(second, table.Allocate());
    }

    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("windows10.0")]
    public void D3D12DescriptorPreflightRejectsPartialFitsAndReusesFreedSlots()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10))
        {
            return;
        }
        var slots = new D3D12DescriptorSlots(2, "test");
        int first = slots.Allocate();
        Assert.Throws<InvalidOperationException>(() => slots.EnsureAvailable(2));
        Assert.NotEqual(first, slots.Allocate());
        Assert.Throws<InvalidOperationException>(() => slots.Allocate());
        slots.Release(first);
        Assert.Equal(first, slots.Allocate());
    }
}
