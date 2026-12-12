using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Rendering;
using Aibou.Rendering.Shaders.Modules;
using Aibou.Rendering.Sprites;
using Aibou.Rhi;
using Aibou.Shaders;
using Xunit;

namespace Aibou.UnitTests;

public sealed class RetroPipelineTests
{
    [Fact]
    public void ThreeDfxDacFilter_UsesAsymmetricFourTapWeights()
    {
        Float3 left = new Float3(1f, 0f, 0f);
        Float3 center = new Float3(0f, 1f, 0f);
        Float3 right = new Float3(0f, 0f, 1f);
        Float3 farRight = new Float3(1f, 1f, 1f);
        Float3 filtered = RetroShaderModule.Apply3dfx22BitDacFilter(left, center, right, farRight);
        Assert.Equal(0.25f, filtered.x, 5);
        Assert.Equal(0.5f, filtered.y, 5);
        Assert.Equal(0.5f, filtered.z, 5);
    }

    [Fact]
    public void Rgb555Quantization_PreservesAlphaAndRoundsChannelsToFiveBits()
    {
        byte[] pixels = [0, 128, 255, 17, 127, 200, 3, 240];
        RetroTextureQuantizer.QuantizeRgb555(pixels);
        Assert.Equal((byte)17, pixels[3]);
        Assert.Equal((byte)240, pixels[7]);
        foreach (int i in new[] { 0, 1, 2, 4, 5, 6 })
            Assert.Contains(pixels[i], Enumerable.Range(0, 32).Select(n => (byte)((n * 255 + 15) / 31)));
        var texture = new AibouTexture { Width = 2, Height = 1, RgbaPixels = [128, 128, 128, 37, 128, 128, 128, 61] };
        RetroTextureQuantizer.QuantizeRgb555(texture, dither: true);
        Assert.Equal((byte)37, texture.RgbaPixels[3]);
        Assert.Equal((byte)61, texture.RgbaPixels[7]);
        Assert.NotEqual(texture.RgbaPixels[0], texture.RgbaPixels[4]);
    }

    [Fact]
    public void ThreePointFilter_UsesTriangleRatherThanFourthBilinearTexel()
    {
        var image = new GpuTexture2D<Float4>(
            [new Float4(0f), new Float4(1f, 0f, 0f, 1f),
             new Float4(0f, 1f, 0f, 1f), new Float4(0f, 0f, 1f, 1f)], 2, 2);
        Float4 result = RetroShaderModule.SampleN64ThreePoint(image, default, new Float2(0.5f, 0.5f));
        Assert.Equal(0.5f, result.x, 3);
        Assert.Equal(0.5f, result.y, 3);
        Assert.Equal(0f, result.z, 3);
    }

    [Fact]
    public void BayerDither_QuantizesIntoFiveBitRgbCodes()
    {
        Float3 value = new Float3(0.5f);
        int raised = 0;
        for (int y = 0; y < 4; y++)
        {
            for (int x = 0; x < 4; x++)
            {
                Float3 result = RetroShaderModule.ApplyOrderedBayer4x4Dither(value, new Float2(x, y), 31f);
                Assert.True(result.x == 15f / 31f || result.x == 16f / 31f);
                if (result.x > 0.5f) raised++;
            }
        }
        Assert.Equal(8, raised);
    }

    [Fact]
    public void OptionalEffects_DefaultOff_AndMirrorMappedInBothBackends()
    {
        var options = new RendererOptions();
        Assert.False(options.EnableBloom);
        Assert.False(options.EnableFxaa);
        Assert.False(options.EnableRetroPost);
        Assert.Equal(2, (int)RhiAddressMode.Mirror);
        Assert.Equal(4, (int)SpriteSampler.LinearMirror);
        Assert.Equal(5, (int)SpriteSampler.PointMirror);

        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Aibou.slnx")))
            directory = directory.Parent;
        Assert.NotNull(directory);
        string root = directory.FullName;
        string d3d = File.ReadAllText(Path.Combine(root, "src", "graphics", "Aibou.Rhi.D3D12", "D3D12RhiDevice.cs"));
        string web = File.ReadAllText(Path.Combine(root, "src", "graphics", "Aibou.Rhi.WebGpu", "wwwroot", "aibou-webgpu.js"));
        Assert.Contains("D3D12_TEXTURE_ADDRESS_MODE_MIRROR", d3d, StringComparison.Ordinal);
        Assert.Contains("addressModeU: 'mirror-repeat'", web, StringComparison.Ordinal);
        Assert.Contains("addressModeV: 'mirror-repeat'", web, StringComparison.Ordinal);
        Assert.Contains("const depthView = (dKey !== 0 && textureViews.get(dKey)) || defaultZeroRgba16fView;", web,
            StringComparison.Ordinal);
        Assert.Contains("{ binding: 5, resource: depthView }", web, StringComparison.Ordinal);
    }
}
