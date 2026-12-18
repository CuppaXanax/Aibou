using Aibou.Compositing;
using Aibou.Drawing;
using Aibou.Drawing.Gpu;
using Aibou.Rhi;
using Aibou.Rhi.D3D12;
using Aibou.Shaders;
using Xunit;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
public sealed class CompositingIntegrationTests
{
    [Fact]
    public void NamedPassExportsAreStableAndIndependent()
    {
        LinearRgba[] foreground = [LinearRgba.FromStraight(1, 0, 0, .5f)];
        CompositingLayer[] layers = [new(1, 1, foreground, System.Numerics.Matrix3x2.Identity)];
        CompositingPassGraph graph = new CompositingPassGraph()
            .AddPass("Beauty", 1, 1, layers)
            .AddPass("Matte", 1, 1, []);
        LinearRgba[] output = new LinearRgba[1];

        graph.ExportPass("Beauty", output);
        Assert.Equal(foreground[0], output[0]);
        graph.ExportPass("Matte", output);
        Assert.Equal(LinearRgba.Transparent, output[0]);
        Assert.Equal(new[] { "Beauty", "Matte" }, graph.PassNames);
    }

    [Fact]
    public void PreparedGpuLayersReuseUploadsRenderPixelsAndRetireThroughRhiFence()
    {
        using D3D12RhiDevice device = new(new D3D12RhiOptions
        {
            InitialWidth = 8,
            InitialHeight = 8,
            AdapterPreference = RhiAdapterPreference.Software
        });
        using GpuDrawingDevice drawing = new(device, new DxcShaderCompiler());
        using GpuDrawingTarget target = (GpuDrawingTarget)drawing.CreateTarget(4, 4);

        LinearRgba[] bluePixels = Enumerable.Repeat(LinearRgba.FromStraight(0, 0, 1, 1), 16).ToArray();
        LinearRgba[] redPixels = Enumerable.Repeat(LinearRgba.FromStraight(1, 0, 0, .5f), 16).ToArray();
        CompositingLayer blue = new(4, 4, bluePixels, System.Numerics.Matrix3x2.Identity);
        CompositingLayer red = new(4, 4, redPixels, System.Numerics.Matrix3x2.Identity);
        using PreparedGpuLayer preparedBlue = GpuCompositor.PrepareLayer(drawing, blue);
        using PreparedGpuLayer preparedRed = GpuCompositor.PrepareLayer(drawing, red);
        PreparedGpuLayer[] prepared = [preparedBlue, preparedRed];

        for (int frame = 0; frame < 2; frame++)
        {
            device.BeginFrame();
            GpuCompositor.Compose(drawing, target, prepared);
            if (frame == 1)
            {
                preparedRed.Dispose();
                preparedBlue.Dispose();
                Assert.True(device.PendingDeferredReleases >= 2);
            }

            device.EndFrame();
            device.WaitIdle();
            byte[] pixels = new byte[4 * 4 * 4];
            Assert.True(target.TryReadPixels(pixels, 4 * 4));
            Assert.InRange(pixels[0], (byte)126, (byte)129);
            Assert.Equal((byte)0, pixels[1]);
            Assert.InRange(pixels[2], (byte)126, (byte)129);
            Assert.Equal((byte)255, pixels[3]);

            if (frame == 1)
            {
                device.BeginFrame();
                Assert.Equal(0, device.PendingDeferredReleases);
                device.EndFrame();
                device.WaitIdle();
            }
        }

        LinearRgba[] whitePixels = Enumerable.Repeat(LinearRgba.FromStraight(1, 1, 1, 1), 16).ToArray();
        using PreparedGpuLayer screen = GpuCompositor.PrepareLayer(
            drawing,
            new CompositingLayer(4, 4, whitePixels, System.Numerics.Matrix3x2.Identity,
                blendMode: CompositingBlendMode.Screen));
        device.BeginFrame();
        Assert.Throws<NotSupportedException>(() => GpuCompositor.Compose(drawing, target, [screen]));
        device.EndFrame();
        device.WaitIdle();
        byte[] unchanged = new byte[4 * 4 * 4];
        Assert.True(target.TryReadPixels(unchanged, 4 * 4));
        Assert.InRange(unchanged[0], (byte)126, (byte)129);
        Assert.Equal((byte)0, unchanged[1]);
        Assert.InRange(unchanged[2], (byte)126, (byte)129);
        Assert.Equal((byte)255, unchanged[3]);
    }
}
