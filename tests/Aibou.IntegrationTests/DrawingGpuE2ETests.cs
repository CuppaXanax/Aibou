using System.Numerics;
using Aibou.Drawing;
using Aibou.Drawing.Gpu;
using Aibou.Drawing.Software;
using Aibou.RHI;
using Aibou.RHI.D3D12;
using Aibou.RHI.Vulkan;
using Aibou.Shaders;
using Xunit;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
[Collection("AllocationGate")]
public sealed class DrawingGpuE2ETests
{
    private const int ComparisonTolerance = 20;
    private const int TargetSize = 64;

    [Fact]
    public void SamplingRenderedTexture_ResumesDestinationPassAndPreservesClip()
    {
        if (!VulkanTestEnvironment.HasVulkanRuntimeAndSpirvDxc)
        {
            throw Xunit.Sdk.SkipException.ForSkip("Vulkan runtime or SPIR-V compiler unavailable.");
        }
        using var device = new VulkanRHIDevice(new VulkanRHIOptions { EnableValidation = true });
        using var drawing = new GpuDrawingDevice(device, new SpirvDxcShaderCompiler());
        using var source = drawing.CreateTarget(16, 16);
        using var destination = drawing.CreateTarget(16, 16);
        device.BeginFrame();
        using (var canvas = drawing.BeginDraw(source))
        {
            canvas.Clear(DrawingColor.Red);
        }
        using (var canvas = drawing.BeginDraw(destination))
        {
            canvas.Clear(DrawingColor.Blue);
            canvas.ClipRect(new(4, 4, 8, 8));
            canvas.DrawImage(source, new(0, 0, 16, 16), new(0, 0, 16, 16));
        }
        device.EndFrame();
        device.WaitIdle();
        byte[] rgba = new byte[16 * 16 * 4];
        Assert.True(destination.TryReadPixels(rgba, 16 * 4));
        Assert.Equal(255, rgba[2]);
        Assert.Equal(255, rgba[(8 * 16 + 8) * 4]);
        Assert.Equal(0, device.ValidationErrorCount);
    }

    [Fact]
    public void DeviceReplay_SubmitsWarmedGlyphFramesWithoutAllocating()
    {
        string cache = CreateShaderCacheDirectory();
        try
        {
            using D3D12RHIDevice rhi = CreateWarpDevice();
            using GpuDrawingDevice gpu = new(rhi, new DxcShaderCompiler(cacheDirectory: cache))
            {
                MsdfGenerator = DrawingMsdfGenerator.Generate
            };
            using GpuDrawingTarget first = (GpuDrawingTarget)gpu.CreateTarget(TargetSize, TargetSize);
            using GpuDrawingTarget second = (GpuDrawingTarget)gpu.CreateTarget(TargetSize, TargetSize);
            VariableOutlineGlyphFace face = new();
            DrawingGlyphRun run = new(face, 12, [new DrawingPositionedGlyph(1, Vector2.Zero, default)]);
            DrawingGlyphRun text = new BasicDrawingTextShaper().Shape("O O".AsSpan(),
                new DrawingTextStyle(new VectorBuiltinFontFace(), 28, DrawingColor.White));
            DrawingDisplayList list = new DrawingDisplayListBuilder()
                .Clear(DrawingColor.Transparent)
                .DrawGlyphRun(run, new Vector2(4, 4), DrawingBrush.Solid(DrawingColor.Red))
                .DrawGlyphRun(text, new Vector2(4, 48), DrawingBrush.Solid(DrawingColor.White))
                .Build();
            void Frame(GpuDrawingTarget target)
            {
                rhi.BeginFrame();
                gpu.DrawDisplayList(target, list);
                rhi.EndFrame();
            }
            for (int i = 0; i < 20; i++)
            {
                Frame(first);
            }
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 50; i++)
            {
                Frame(i % 2 == 0 ? first : second);
            }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            rhi.WaitIdle();
            Assert.Equal(0, allocated);
            Assert.Equal(1, face.VariableOutlineAttempts);
            byte[] pixels = new byte[TargetSize * TargetSize * 4];
            Assert.True(second.TryReadPixels(pixels, TargetSize * 4));
            Assert.Equal(255, pixels[(8 * TargetSize + 8) * 4]);
            Assert.Equal(0, pixels[(20 * TargetSize + 20) * 4 + 3]);
            Assert.True(pixels[(37 * TargetSize + 8) * 4 + 3] > 220);
            Assert.Equal(0, pixels[(37 * TargetSize + 13) * 4 + 3]);
            Assert.Equal(0, pixels[(37 * TargetSize + 26) * 4 + 3]);
            Assert.True(pixels[(37 * TargetSize + 36) * 4 + 3] > 220);
        }
        finally
        {
            if (Directory.Exists(cache))
            {
                Directory.Delete(cache, recursive: true);
            }
        }
    }

    [Fact]
    public void GlyphAtlas_ReusesRealDistanceFieldAcrossSizesAndRotation()
    {
        const int size = 128;
        string cache = CreateShaderCacheDirectory();
        try
        {
            using D3D12RHIDevice rhi = CreateWarpDevice();
            using GpuDrawingDevice gpu = new(rhi, new DxcShaderCompiler(cacheDirectory: cache))
            {
                MsdfGenerator = DrawingMsdfGenerator.Generate
            };
            using GpuDrawingTarget target = (GpuDrawingTarget)gpu.CreateTarget(size, size);
            VariableOutlineGlyphFace face = new();
            DrawingFontVariations variations = new([new DrawingFontVariation(0x77676874, 650)]);
            DrawingGlyphRun Run(float em) => new(face, em,
                [new DrawingPositionedGlyph(1, Vector2.Zero, face.GetGlyphMetrics(1, em, variations))], variations);
            DrawingGlyphRun small = Run(12);
            DrawingGlyphRun large = Run(96);
            DrawingBrush brush = DrawingBrush.Solid(DrawingColor.Red);
            rhi.BeginFrame();
            using (GpuDrawingCanvas canvas = gpu.BeginDraw(target))
            {
                canvas.Clear(DrawingColor.Transparent);
                canvas.DrawGlyphRun(small, new Vector2(4, 4), brush);
                canvas.SetTransform(new Matrix3x2(0, 1, -1, 0, 120.5f, 16));
                canvas.DrawGlyphRun(large, Vector2.Zero, brush);
                Vector2 offscreen = new(200, 200);
                for (int i = 0; i < 32; i++)
                {
                    canvas.DrawGlyphRun(small, offscreen, brush);
                }
                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 100; i++)
                {
                    canvas.DrawGlyphRun(large, offscreen, brush);
                }
                Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
            }
            rhi.EndFrame();
            rhi.WaitIdle();

            Assert.Equal(1, face.VariableOutlineAttempts);
            Assert.Same(variations, face.LastVariations);
            byte[] pixels = new byte[size * size * 4];
            Assert.True(target.TryReadPixels(pixels, size * 4));
            byte Alpha(int x, int y) => pixels[(y * size + x) * 4 + 3];
            // The 8-bit distance field can round the half-pixel boundary by one alpha step at 12 px.
            Assert.InRange(Alpha(3, 10), (byte)0, (byte)1);
            Assert.True(Alpha(4, 10) > 240);
            Assert.True(Alpha(15, 10) > 240);
            Assert.InRange(Alpha(16, 10), (byte)0, (byte)1);
            Assert.Equal(0, Alpha(23, 64));
            Assert.InRange(Alpha(24, 64), (byte)115, (byte)140);
            Assert.True(Alpha(25, 64) > 240);
            Assert.True(Alpha(119, 111) > 220);
            Assert.Equal(0, Alpha(119, 113));
            Assert.Equal(0, Alpha(123, 16));
            Assert.Equal(255, pixels[(64 * size + 72) * 4]);
            Assert.Equal(0, pixels[(64 * size + 72) * 4 + 1]);
        }
        finally
        {
            if (Directory.Exists(cache))
            {
                Directory.Delete(cache, recursive: true);
            }
        }
    }

    [Fact]
    public void GlyphAtlas_ResolvesMixedFallbackGlyphsAndOnlyTintsCoverage()
    {
        string cache = CreateShaderCacheDirectory();
        try
        {
            using D3D12RHIDevice rhi = CreateWarpDevice();
            using GpuDrawingDevice gpu = new(rhi, new DxcShaderCompiler(cacheDirectory: cache));
            using GpuDrawingTarget target = (GpuDrawingTarget)gpu.CreateTarget(TargetSize, TargetSize);
            MixedGlyphFace mixed = new();
            DrawingFontFallbackChain chain = new(new VectorBuiltinFontFace(), mixed);
            Assert.True(chain.TryGetGlyphId(0x4e00, out uint text));
            Assert.True(chain.TryGetGlyphId(0x1f600, out uint emoji));
            DrawingGlyphRun run = new(chain, 12, [
                new(text, new Vector2(4, 4), chain.GetGlyphMetrics(text, 12)),
                new(emoji, new Vector2(20, 4), chain.GetGlyphMetrics(emoji, 12))
            ]);
            DrawingBrush brush = DrawingBrush.Solid(DrawingColor.Red);
            rhi.BeginFrame();
            using (GpuDrawingCanvas canvas = gpu.BeginDraw(target))
            {
                canvas.Clear(DrawingColor.Transparent);
                canvas.DrawGlyphRun(run, Vector2.Zero, brush);
                canvas.DrawGlyphRun(run, new Vector2(0, 16), brush);
            }
            rhi.EndFrame();
            rhi.WaitIdle();

            Assert.Equal(2, mixed.Rasterizations);
            byte[] pixels = new byte[TargetSize * TargetSize * 4];
            Assert.True(target.TryReadPixels(pixels, TargetSize * 4));
            foreach (int y in new[] { 8, 24 })
            {
                int left = (y * TargetSize + 8) * 4;
                int right = (y * TargetSize + 24) * 4;
                Assert.True(pixels[left] > 240 && pixels[left + 1] < 10);
                Assert.True(pixels[right] < 10 && pixels[right + 1] > 240);
            }
        }
        finally
        {
            if (Directory.Exists(cache))
            {
                Directory.Delete(cache, recursive: true);
            }
        }
    }

    private sealed class MixedGlyphFace : IDrawingRasterFontFace, IDrawingColorGlyphFontFace
    {
        public int Rasterizations { get; private set; }
        public string FamilyName => "Mixed";
        public float UnitsPerEm => 12;
        public float Ascent => 12;
        public float Descent => 0;
        public float LineGap => 0;
        public DrawingFontRasterCapabilities RasterCapabilities => DrawingFontRasterCapabilities.Hinting |
            DrawingFontRasterCapabilities.GrayscaleCoverage | DrawingFontRasterCapabilities.PremultipliedColor;
        public bool TryGetGlyphId(int codePoint, out uint glyphId)
        {
            glyphId = codePoint switch { 0x4e00 => 1u, 0x1f600 => 2u, _ => 0u };
            return glyphId != 0;
        }

        public DrawingGlyphMetrics GetGlyphMetrics(uint glyphId, float fontSize) =>
            new(12, Vector2.Zero, new DrawingRect(0, 0, 8, 8));
        public bool TryGetGlyphOutline(uint glyphId, float fontSize, DrawingPathBuilder builder) => false;
        public bool IsColorGlyph(uint glyphId) => glyphId == 2;

        public bool TryRasterizeGlyph(uint glyphId, float fontSize, DrawingGlyphCacheVariant variant,
            out DrawingGlyphRaster raster)
        {
            Rasterizations++;
            int stride = variant.PixelFormat == DrawingPixelFormat.A8Unorm ? 8 : 32;
            byte[] pixels = new byte[stride * 8];
            Array.Fill(pixels, byte.MaxValue);
            if (stride == 32 && IsColorGlyph(glyphId))
            {
                for (int i = 0; i < pixels.Length; i += 4)
                {
                    pixels[i] = pixels[i + 2] = 0;
                }
            }
            raster = new DrawingGlyphRaster(pixels, new DrawingGlyphRasterInfo(8, 8, stride, variant.PixelFormat,
                variant.AlphaMode, Vector2.Zero, GetGlyphMetrics(glyphId, fontSize)));
            return true;
        }
    }

    [Fact]
    public void DrawingOperationsAndWrappedTexture_MatchSoftwareOutput()
    {
        string cache = CreateShaderCacheDirectory();
        try
        {
            using D3D12RHIDevice rhi = CreateWarpDevice();
            DxcShaderCompiler compiler = new(cacheDirectory: cache);
            using GpuDrawingDevice gpu = new(rhi, compiler);
            using GpuDrawingTarget target = (GpuDrawingTarget)gpu.CreateTarget(TargetSize, TargetSize);
            byte[] imagePixels = [255, 0, 0, 255, 0, 255, 0, 255, 0, 0, 255, 255, 255, 255, 255, 255];
            using IDrawingImage image = gpu.CreateImage(2, 2, DrawingPixelFormat.Rgba8Unorm, DrawingAlphaMode.Premultiplied, imagePixels);

            rhi.BeginFrame();
            using (GpuDrawingCanvas canvas = gpu.BeginDraw(target))
            {
                canvas.Clear(new DrawingColor(0, 0, 0, 0));
                DrawScene(canvas, image);
            }
            rhi.EndFrame();
            rhi.WaitIdle();
            byte[] gpuPixels = new byte[TargetSize * TargetSize * 4];
            Assert.True(target.TryReadPixels(gpuPixels, TargetSize * 4));
            using SoftwareDrawingDevice software = new();
            using IDrawingTarget softwareTarget = software.CreateTarget(TargetSize, TargetSize);
            using IDrawingImage softwareImage = software.CreateImage(2, 2, DrawingPixelFormat.Rgba8Unorm,
                DrawingAlphaMode.Premultiplied, imagePixels);
            using (IDrawingCanvas canvas = softwareTarget.CreateCanvas())
            {
                canvas.Clear(new DrawingColor(0, 0, 0, 0));
                DrawScene(canvas, softwareImage);
            }
            byte[] softwarePixels = new byte[TargetSize * TargetSize * 4];
            Assert.True(softwareTarget.TryReadPixels(softwarePixels, TargetSize * 4));
            AssertPixelsClose(softwarePixels, gpuPixels);

            RHITextureHandle external = rhi.CreateTexture(new RHITextureDesc(TargetSize, TargetSize,
                RHIFormat.R8G8B8A8_UNorm, RHITextureUsage.RenderTarget | RHITextureUsage.ShaderResource | RHITextureUsage.CopySrc));
            using (GpuDrawingTarget wrapped = gpu.WrapTexture(external, TargetSize, TargetSize))
            {
                rhi.BeginFrame();
                using GpuDrawingCanvas canvas = gpu.BeginDraw(wrapped);
                canvas.Clear(DrawingColor.Transparent);
                canvas.FillRect(new DrawingRect(4, 4, 20, 20), DrawingBrush.Solid(DrawingColor.Green));
                canvas.Dispose();
                rhi.EndFrame();
                rhi.WaitIdle();
                byte[] wrappedPixels = new byte[TargetSize * TargetSize * 4];
                Assert.True(wrapped.TryReadPixels(wrappedPixels, TargetSize * 4));
                Assert.True(wrappedPixels[(10 * TargetSize + 10) * 4 + 1] > 200);
            }
            rhi.DestroyTexture(external);
        }
        finally
        {
            if (Directory.Exists(cache))
            {
                Directory.Delete(cache, recursive: true);
            }
        }
    }

    [Fact]
    public void LayerOpacityAndGeneratedArtifacts_WorkOnGpu()
    {
        Assert.True(DrawingShaders.Fill.TryGetArtifact(ShaderLanguage.Hlsl, out GeneratedShaderArtifact? first));
        Assert.False(string.IsNullOrWhiteSpace(first!.Source));
        Assert.True(DrawingShaders.Fill.TryGetArtifact(ShaderLanguage.Wgsl, out GeneratedShaderArtifact? second));
        Assert.False(string.IsNullOrWhiteSpace(second!.Source));

        string cache = CreateShaderCacheDirectory();
        try
        {
            using D3D12RHIDevice rhi = CreateWarpDevice();
            using GpuDrawingDevice gpu = new(rhi, new DxcShaderCompiler(cacheDirectory: cache));
            using GpuDrawingTarget target = (GpuDrawingTarget)gpu.CreateTarget(TargetSize, TargetSize);
            rhi.BeginFrame();
            using (GpuDrawingCanvas canvas = gpu.BeginDraw(target))
            {
                canvas.Clear(DrawingColor.Transparent);
                canvas.PushLayer(new DrawingLayerDesc(opacity: 0.5f));
                canvas.FillRect(new DrawingRect(8, 8, 32, 32), DrawingBrush.Solid(DrawingColor.Red));
                canvas.PopLayer();
            }
            rhi.EndFrame();
            rhi.WaitIdle();

            byte[] pixels = new byte[TargetSize * TargetSize * 4];
            Assert.True(target.TryReadPixels(pixels, TargetSize * 4));
            int pixelOffset = (16 * TargetSize + 16) * 4;
            Assert.InRange(pixels[pixelOffset], 115, 145);
            Assert.InRange(pixels[pixelOffset + 3], 115, 145);
        }
        finally
        {
            if (Directory.Exists(cache))
            {
                Directory.Delete(cache, recursive: true);
            }
        }
    }

    [Fact]
    public void ClipRect_FlushesGeometryQueuedBeforeTheClip()
    {
        string cache = CreateShaderCacheDirectory();
        try
        {
            using D3D12RHIDevice rhi = CreateWarpDevice();
            using GpuDrawingDevice gpu = new(rhi, new DxcShaderCompiler(cacheDirectory: cache));
            using GpuDrawingTarget target = (GpuDrawingTarget)gpu.CreateTarget(TargetSize, TargetSize);
            rhi.BeginFrame();
            using (GpuDrawingCanvas canvas = gpu.BeginDraw(target))
            {
                canvas.Clear(DrawingColor.Transparent);
                canvas.FillRect(new DrawingRect(4, 4, 24, 24), DrawingBrush.Solid(DrawingColor.Red));
                canvas.Save();
                canvas.ClipRect(new DrawingRect(32, 32, 16, 16));
                canvas.FillRect(new DrawingRect(0, 0, 64, 64), DrawingBrush.Solid(DrawingColor.Green));
                canvas.Restore();
            }
            rhi.EndFrame();
            rhi.WaitIdle();

            byte[] pixels = new byte[TargetSize * TargetSize * 4];
            Assert.True(target.TryReadPixels(pixels, TargetSize * 4));
            int earlier = (12 * TargetSize + 12) * 4;
            Assert.True(pixels[earlier] > 200);
            Assert.True(pixels[earlier + 1] < 20);
            int clipped = (12 * TargetSize + 20) * 4;
            Assert.True(pixels[clipped] > 200);
            Assert.True(pixels[clipped + 1] < 20);
            int insideClip = (36 * TargetSize + 36) * 4;
            Assert.True(pixels[insideClip + 1] > 200);
        }
        finally
        {
            if (Directory.Exists(cache))
            {
                Directory.Delete(cache, recursive: true);
            }
        }
    }

    [Fact]
    public void TranslatedLayer_PreservesTransformAndCompositesOpacity()
    {
        string cache = CreateShaderCacheDirectory();
        try
        {
            using D3D12RHIDevice rhi = CreateWarpDevice();
            using GpuDrawingDevice gpu = new(rhi, new DxcShaderCompiler(cacheDirectory: cache));
            using GpuDrawingTarget target = (GpuDrawingTarget)gpu.CreateTarget(TargetSize, TargetSize);
            rhi.BeginFrame();
            using (GpuDrawingCanvas canvas = gpu.BeginDraw(target))
            {
                canvas.Clear(DrawingColor.Transparent);
                canvas.Translate(16, 0);
                canvas.PushLayer(new DrawingLayerDesc(opacity: 0.5f));
                canvas.FillRect(new DrawingRect(0, 0, 16, 16), DrawingBrush.Solid(DrawingColor.Red));
                canvas.PopLayer();
            }
            rhi.EndFrame();
            rhi.WaitIdle();

            byte[] pixels = new byte[TargetSize * TargetSize * 4];
            Assert.True(target.TryReadPixels(pixels, TargetSize * 4));
            int translated = (8 * TargetSize + 20) * 4;
            Assert.InRange(pixels[translated], 115, 145);
            Assert.InRange(pixels[translated + 3], 115, 145);
            int untransformed = (8 * TargetSize + 8) * 4;
            Assert.Equal(0, pixels[untransformed + 3]);
        }
        finally
        {
            if (Directory.Exists(cache))
            {
                Directory.Delete(cache, recursive: true);
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RadialGradient_IsEvaluatedPerPixelOnGpu(bool glyph)
    {
        string cache = CreateShaderCacheDirectory();
        try
        {
            using D3D12RHIDevice rhi = CreateWarpDevice();
            using GpuDrawingDevice gpu = new(rhi, new DxcShaderCompiler(cacheDirectory: cache));
            using GpuDrawingTarget target = (GpuDrawingTarget)gpu.CreateTarget(TargetSize, TargetSize);
            DrawingGradientStop[] stops = [new(0, DrawingColor.Red), new(1, DrawingColor.Blue)];
            rhi.BeginFrame();
            using (GpuDrawingCanvas canvas = gpu.BeginDraw(target))
            {
                canvas.Clear(DrawingColor.Transparent);
                DrawingBrush brush = DrawingBrush.RadialGradient(new Vector2(32, 32), 28, stops);
                if (glyph)
                {
                    gpu.MsdfGenerator = DrawingMsdfGenerator.Generate;
                    DrawingGlyphRun run = new(new VariableOutlineGlyphFace(), TargetSize,
                        [new DrawingPositionedGlyph(1, Vector2.Zero, default)]);
                    canvas.DrawGlyphRun(run, Vector2.Zero, brush);
                }
                else
                {
                    canvas.FillRect(new DrawingRect(0, 0, TargetSize, TargetSize), brush);
                }
            }
            rhi.EndFrame();
            rhi.WaitIdle();

            byte[] pixels = new byte[TargetSize * TargetSize * 4];
            Assert.True(target.TryReadPixels(pixels, TargetSize * 4));
            int center = (32 * TargetSize + 32) * 4;
            Assert.True(pixels[center] > 220);
            Assert.True(pixels[center + 2] < 30);
            int corner = (2 * TargetSize + 2) * 4;
            Assert.True(pixels[corner + 2] > 220);
            Assert.True(pixels[corner] < 30);
        }
        finally
        {
            if (Directory.Exists(cache))
            {
                Directory.Delete(cache, recursive: true);
            }
        }
    }

    [Fact]
    public void FillPath_ImageBrushSamplesItsTexture()
    {
        string cache = CreateShaderCacheDirectory();
        try
        {
            using D3D12RHIDevice rhi = CreateWarpDevice();
            using GpuDrawingDevice gpu = new(rhi, new DxcShaderCompiler(cacheDirectory: cache));
            using GpuDrawingTarget target = (GpuDrawingTarget)gpu.CreateTarget(TargetSize, TargetSize);
            byte[] bluePixels = [0, 0, 255, 255, 0, 0, 255, 255, 0, 0, 255, 255, 0, 0, 255, 255];
            using IDrawingImage image = gpu.CreateImage(2, 2, DrawingPixelFormat.Rgba8Unorm,
                DrawingAlphaMode.Premultiplied, bluePixels);
            rhi.BeginFrame();
            using (GpuDrawingCanvas canvas = gpu.BeginDraw(target))
            {
                canvas.Clear(DrawingColor.Transparent);
                canvas.FillPath(DrawingPath.CreateRect(new DrawingRect(8, 8, 32, 32)),
                    DrawingBrush.Image(image, Matrix3x2.Identity));
            }
            rhi.EndFrame();
            rhi.WaitIdle();

            byte[] pixels = new byte[TargetSize * TargetSize * 4];
            Assert.True(target.TryReadPixels(pixels, TargetSize * 4));
            int sample = (24 * TargetSize + 24) * 4;
            Assert.True(pixels[sample + 2] > 220);
            Assert.True(pixels[sample] < 30);
            Assert.True(pixels[sample + 1] < 30);
        }
        finally
        {
            if (Directory.Exists(cache))
            {
                Directory.Delete(cache, recursive: true);
            }
        }
    }

    [Fact]
    public void A8Textures_ReadBackAndTintAsCoverage()
    {
        string cache = CreateShaderCacheDirectory();
        try
        {
            using D3D12RHIDevice rhi = CreateWarpDevice();
            using GpuDrawingDevice gpu = new(rhi, new DxcShaderCompiler(cacheDirectory: cache));
            using GpuDrawingTarget target = (GpuDrawingTarget)gpu.CreateTarget(TargetSize, TargetSize);
            using GpuDrawingTarget mask = (GpuDrawingTarget)gpu.CreateTarget(4, 4, DrawingPixelFormat.A8Unorm);
            using IDrawingImage image = gpu.CreateImage(1, 1, DrawingPixelFormat.A8Unorm,
                DrawingAlphaMode.Premultiplied, [128]);

            rhi.BeginFrame();
            using (GpuDrawingCanvas canvas = gpu.BeginDraw(mask))
            {
                canvas.Clear(DrawingColor.White);
            }

            using (GpuDrawingCanvas canvas = gpu.BeginDraw(target))
            {
                canvas.Clear(DrawingColor.Transparent);
                canvas.DrawImage(image, new DrawingRect(0, 0, 1, 1), new DrawingRect(8, 8, 16, 16));
            }
            rhi.EndFrame();
            rhi.WaitIdle();

            byte[] maskPixels = new byte[16];
            Assert.True(mask.TryReadPixels(maskPixels, 4));
            Assert.All(maskPixels, pixel => Assert.Equal(255, pixel));
            byte[] pixels = new byte[TargetSize * TargetSize * 4];
            Assert.True(target.TryReadPixels(pixels, TargetSize * 4));
            int sample = (12 * TargetSize + 12) * 4;
            Assert.InRange(pixels[sample], 120, 136);
            Assert.InRange(pixels[sample + 1], 120, 136);
            Assert.InRange(pixels[sample + 2], 120, 136);
            Assert.InRange(pixels[sample + 3], 120, 136);
        }
        finally
        {
            if (Directory.Exists(cache))
            {
                Directory.Delete(cache, recursive: true);
            }
        }
    }

    [Fact]
    public void GlyphAtlas_PrioritizesColorAndCachesHintedCoverageWithoutHitAllocations()
    {
        string cache = CreateShaderCacheDirectory();
        try
        {
            using D3D12RHIDevice rhi = CreateWarpDevice();
            using GpuDrawingDevice gpu = new(rhi, new DxcShaderCompiler(cacheDirectory: cache));
            using GpuDrawingTarget target = (GpuDrawingTarget)gpu.CreateTarget(TargetSize, TargetSize);
            RasterAtlasGlyphFace face = new();
            DrawingGlyphMetrics metrics = new(8, Vector2.Zero, new DrawingRect(0, 0, 8, 8));
            DrawingGlyphMetrics bitmapOnlyMetrics = new(8, Vector2.Zero, default);
            DrawingPositionedGlyph[] glyphs =
            [
                new DrawingPositionedGlyph(10, new Vector2(8, 8), bitmapOnlyMetrics),
                new DrawingPositionedGlyph(11, new Vector2(24, 8), metrics)
            ];
            DrawingGlyphRun run = new(face, 8, glyphs);
            DrawingGlyphRun colorRun = new(face, 8, glyphs.AsSpan(0, 1));
            DrawingGlyphRun coverageRun = new(face, 8, glyphs.AsSpan(1, 1));
            DrawingBrush brush = DrawingBrush.Solid(DrawingColor.Red);

            rhi.BeginFrame();
            using (GpuDrawingCanvas canvas = gpu.BeginDraw(target))
            {
                canvas.Clear(DrawingColor.Transparent);
                for (int i = 0; i < 30; i++)
                {
                    canvas.DrawGlyphRun(colorRun, Vector2.Zero, brush);
                    canvas.DrawGlyphRun(coverageRun, Vector2.Zero, brush);
                }
                Assert.Equal(1, face.CoverageRasterizationsForGlyph11);
                Assert.Equal(1, face.ColorMissRasterizationsForGlyph11);

                long colorBefore = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 10; i++)
                {
                    canvas.DrawGlyphRun(colorRun, Vector2.Zero, brush);
                }
                long colorAllocations = GC.GetAllocatedBytesForCurrentThread() - colorBefore;
                long coverageBefore = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 10; i++)
                {
                    canvas.DrawGlyphRun(coverageRun, Vector2.Zero, brush);
                }
                long coverageAllocations = GC.GetAllocatedBytesForCurrentThread() - coverageBefore;

                Assert.Equal(0, colorAllocations);
                Assert.Equal(0, coverageAllocations);
            }
            rhi.EndFrame();
            rhi.WaitIdle();

            byte[] pixels = new byte[TargetSize * TargetSize * 4];
            Assert.True(target.TryReadPixels(pixels, TargetSize * 4));
            int color = (12 * TargetSize + 12) * 4;
            Assert.True(pixels[color + 1] > 220);
            Assert.True(pixels[color] < 30);
            int coverage = (12 * TargetSize + 28) * 4;
            Assert.True(pixels[coverage] > 220);
            Assert.True(pixels[coverage + 1] < 30);
            Assert.Equal(1, face.ColorRasterizationsForGlyph10);
            Assert.Equal(1, face.CoverageRasterizationsForGlyph11);
        }
        finally
        {
            if (Directory.Exists(cache))
            {
                Directory.Delete(cache, recursive: true);
            }
        }
    }

    [Fact]
    public void GlyphAtlas_CachesWhitespaceOutlineMissWithoutWarmHitAllocations()
    {
        string cache = CreateShaderCacheDirectory();
        try
        {
            using D3D12RHIDevice rhi = CreateWarpDevice();
            using GpuDrawingDevice gpu = new(rhi, new DxcShaderCompiler(cacheDirectory: cache));
            using GpuDrawingTarget target = (GpuDrawingTarget)gpu.CreateTarget(TargetSize, TargetSize);
            WhitespaceAtlasGlyphFace face = new();
            DrawingGlyphMetrics visibleMetrics = new(8, Vector2.Zero, new DrawingRect(0, 0, 8, 8));
            DrawingGlyphMetrics whitespaceMetrics = new(8, Vector2.Zero, default);
            DrawingPositionedGlyph[] glyphs =
            [
                new DrawingPositionedGlyph(1, new Vector2(8, 8), visibleMetrics),
                new DrawingPositionedGlyph(2, new Vector2(24, 8), whitespaceMetrics),
                new DrawingPositionedGlyph(3, new Vector2(40, 8), whitespaceMetrics)
            ];
            DrawingGlyphRun run = new(face, 8, glyphs);
            DrawingBrush brush = DrawingBrush.Solid(DrawingColor.Red);
            gpu.MsdfGenerator = face.GenerateMsdf;

            rhi.BeginFrame();
            using (GpuDrawingCanvas canvas = gpu.BeginDraw(target))
            {
                canvas.Clear(DrawingColor.Transparent);
                for (int i = 0; i < 30; i++)
                {
                    canvas.DrawGlyphRun(run, Vector2.Zero, brush);
                }

                Assert.Equal(1, face.VisibleRasterizations);
                Assert.Equal(2, face.WhitespaceColorRasterizations);
                Assert.Equal(2, face.WhitespaceCoverageRasterizations);
                Assert.Equal(2, face.WhitespaceMsdfRasterizations);
                Assert.Equal(1, face.FailedOutlineAttempts);
                Assert.Equal(1, face.EmptyOutlineAttempts);

                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 10; i++)
                {
                    canvas.DrawGlyphRun(run, Vector2.Zero, brush);
                }
                long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                Assert.Equal(0, allocated);
            }
            rhi.EndFrame();
            rhi.WaitIdle();

            byte[] pixels = new byte[TargetSize * TargetSize * 4];
            Assert.True(target.TryReadPixels(pixels, TargetSize * 4));
            int visible = (12 * TargetSize + 12) * 4;
            Assert.True(pixels[visible] > 220);
            int whitespace = (12 * TargetSize + 28) * 4;
            Assert.Equal(0, pixels[whitespace + 3]);
            int emptyOutline = (12 * TargetSize + 44) * 4;
            Assert.Equal(0, pixels[emptyOutline + 3]);
        }
        finally
        {
            if (Directory.Exists(cache))
            {
                Directory.Delete(cache, recursive: true);
            }
        }
    }

    [Fact]
    public void GlyphAtlas_MemosNullAndInvalidMsdfResultsUntilGeneratorChanges()
    {
        string cache = CreateShaderCacheDirectory();
        try
        {
            using D3D12RHIDevice rhi = CreateWarpDevice();
            using GpuDrawingDevice gpu = new(rhi, new DxcShaderCompiler(cacheDirectory: cache));
            using GpuDrawingTarget target = (GpuDrawingTarget)gpu.CreateTarget(TargetSize, TargetSize);
            MissedMsdfFontFace face = new();
            DrawingGlyphMetrics visibleMetrics = new(8, Vector2.Zero, new DrawingRect(0, 0, 8, 8));
            DrawingGlyphMetrics emptyMetrics = new(8, Vector2.Zero, default);
            DrawingPositionedGlyph[] glyphs =
            [
                new DrawingPositionedGlyph(7, new Vector2(8, 8), visibleMetrics),
                new DrawingPositionedGlyph(8, new Vector2(24, 8), emptyMetrics)
            ];
            DrawingGlyphRun run = new(face, 8, glyphs);
            int nullCalls = 0;
            int invalidCalls = 0;
            gpu.MsdfGenerator = (_, _, _) =>
            {
                nullCalls++;
                return null;
            };

            rhi.BeginFrame();
            using (GpuDrawingCanvas canvas = gpu.BeginDraw(target))
            {
                for (int i = 0; i < 3; i++)
                {
                    canvas.DrawGlyphRun(run, Vector2.Zero, DrawingBrush.Solid(DrawingColor.White));
                }

                Assert.Equal(2, nullCalls);

                DrawingGlyphRaster invalidRaster = new(new byte[4], new DrawingGlyphRasterInfo(
                    0, 0, 0, DrawingPixelFormat.Rgba8Unorm, DrawingAlphaMode.Premultiplied,
                    Vector2.Zero, default));
                gpu.MsdfGenerator = (_, _, _) =>
                {
                    invalidCalls++;
                    return invalidRaster;
                };
                for (int i = 0; i < 3; i++)
                {
                    canvas.DrawGlyphRun(run, Vector2.Zero, DrawingBrush.Solid(DrawingColor.White));
                }

                Assert.Equal(2, invalidCalls);
                Assert.Equal(2, face.OutlineAttempts);

                int firstGeneratorCalls = 0;
                gpu.MsdfGenerator = (_, _, _) =>
                {
                    firstGeneratorCalls++;
                    return new DrawingGlyphRaster(new byte[4], new DrawingGlyphRasterInfo(
                        1, 1, 4, DrawingPixelFormat.Rgba8Unorm, DrawingAlphaMode.Premultiplied,
                        Vector2.Zero, visibleMetrics));
                };
                for (int i = 0; i < 3; i++)
                {
                    canvas.DrawGlyphRun(run, Vector2.Zero, DrawingBrush.Solid(DrawingColor.White));
                }
                Assert.Equal(2, firstGeneratorCalls);

                int secondGeneratorCalls = 0;
                gpu.MsdfGenerator = (_, _, _) =>
                {
                    secondGeneratorCalls++;
                    return new DrawingGlyphRaster(new byte[4], new DrawingGlyphRasterInfo(
                        1, 1, 4, DrawingPixelFormat.Rgba8Unorm, DrawingAlphaMode.Premultiplied,
                        Vector2.Zero, visibleMetrics));
                };
                for (int i = 0; i < 3; i++)
                {
                    canvas.DrawGlyphRun(run, Vector2.Zero, DrawingBrush.Solid(DrawingColor.White));
                }
                Assert.Equal(2, secondGeneratorCalls);
            }
            rhi.EndFrame();
            rhi.WaitIdle();
        }
        finally
        {
            if (Directory.Exists(cache))
            {
                Directory.Delete(cache, recursive: true);
            }
        }
    }

    [Fact]
    public void GlyphAtlas_UsesVariationAwareOutlineFallback()
    {
        string cache = CreateShaderCacheDirectory();
        try
        {
            using D3D12RHIDevice rhi = CreateWarpDevice();
            using GpuDrawingDevice gpu = new(rhi, new DxcShaderCompiler(cacheDirectory: cache));
            using GpuDrawingTarget target = (GpuDrawingTarget)gpu.CreateTarget(TargetSize, TargetSize);
            VariableOutlineGlyphFace face = new();
            DrawingFontVariations variations = new([new DrawingFontVariation(0x77676874, 650)]);
            DrawingGlyphMetrics metrics = new(8, Vector2.Zero, new DrawingRect(0, 0, 8, 8));
            DrawingPositionedGlyph[] glyphs = [new DrawingPositionedGlyph(1, new Vector2(8, 8), metrics)];
            DrawingGlyphRun run = new(face, 8, glyphs, variations);

            rhi.BeginFrame();
            using (GpuDrawingCanvas canvas = gpu.BeginDraw(target))
            {
                canvas.DrawGlyphRun(run, Vector2.Zero, DrawingBrush.Solid(DrawingColor.White));
                canvas.DrawGlyphRun(run, Vector2.Zero, DrawingBrush.Solid(DrawingColor.White));
                Assert.Equal(1, face.VariableOutlineAttempts);
                Assert.Equal(0, face.NonVariableOutlineAttempts);
                Assert.Same(variations, face.LastVariations);
            }
            rhi.EndFrame();
            rhi.WaitIdle();
        }
        finally
        {
            if (Directory.Exists(cache))
            {
                Directory.Delete(cache, recursive: true);
            }
        }
    }

    [Fact]
    public void GlyphAtlas_ClearsReusedTexelGutterToPreventStaleBleed()
    {
        string cache = CreateShaderCacheDirectory();
        try
        {
            using D3D12RHIDevice rhi = CreateWarpDevice();
            using GpuDrawingDevice gpu = new(rhi, new DxcShaderCompiler(cacheDirectory: cache));
            using GpuDrawingTarget target = (GpuDrawingTarget)gpu.CreateTarget(TargetSize, TargetSize);
            StaleGutterGlyphFace face = new();
            DrawingBrush brush = DrawingBrush.Solid(DrawingColor.White);
            DrawingGlyphMetrics largeMetrics = new(1022, Vector2.Zero, new DrawingRect(0, 0, 1022, 1022));
            DrawingGlyphRun largeRun = new(face, 8,
                [new DrawingPositionedGlyph(1, Vector2.Zero, largeMetrics)]);

            rhi.BeginFrame();
            using (GpuDrawingCanvas canvas = gpu.BeginDraw(target))
            {
                canvas.DrawGlyphRun(largeRun, Vector2.Zero, brush);
            }
            rhi.EndFrame();
            rhi.WaitIdle();

            DrawingGlyphMetrics smallMetrics = new(1, Vector2.Zero, new DrawingRect(0, 0, 1, 1));
            DrawingGlyphRun emptyRun = new(face, 8,
                [new DrawingPositionedGlyph(2, new Vector2(24.25f, 24.25f), smallMetrics)]);
            rhi.BeginFrame();
            using (GpuDrawingCanvas canvas = gpu.BeginDraw(target))
            {
                canvas.Clear(DrawingColor.Transparent);
                canvas.DrawGlyphRun(emptyRun, Vector2.Zero, brush);
            }
            rhi.EndFrame();
            rhi.WaitIdle();

            byte[] pixels = new byte[TargetSize * TargetSize * 4];
            Assert.True(target.TryReadPixels(pixels, TargetSize * 4));
            int edgePixel = (24 * TargetSize + 24) * 4;
            Assert.True(pixels[edgePixel + 3] <= 1, $"Stale atlas gutter contributed alpha {pixels[edgePixel + 3]}.");
        }
        finally
        {
            if (Directory.Exists(cache))
            {
                Directory.Delete(cache, recursive: true);
            }
        }
    }

    [Fact]
    public void GlyphAtlas_EvictsLeastRecentlyUsedUnpinnedGlyphs()
    {
        string cache = CreateShaderCacheDirectory();
        try
        {
            using D3D12RHIDevice rhi = CreateWarpDevice();
            using GpuDrawingDevice gpu = new(rhi, new DxcShaderCompiler(cacheDirectory: cache));
            using GpuDrawingTarget target = (GpuDrawingTarget)gpu.CreateTarget(TargetSize, TargetSize);
            LargeCoverageAtlasFace face = new();
            DrawingGlyphMetrics metrics = new(1, Vector2.Zero, new DrawingRect(0, 0, 1, 1));

            rhi.BeginFrame();
            DrawOneAtlasGlyph(gpu, target, face, metrics, 1);
            DrawOneAtlasGlyph(gpu, target, face, metrics, 2);
            DrawOneAtlasGlyph(gpu, target, face, metrics, 3);
            DrawOneAtlasGlyph(gpu, target, face, metrics, 4);
            DrawOneAtlasGlyph(gpu, target, face, metrics, 1);
            DrawOneAtlasGlyph(gpu, target, face, metrics, 5);
            DrawOneAtlasGlyph(gpu, target, face, metrics, 1);
            DrawOneAtlasGlyph(gpu, target, face, metrics, 2);
            rhi.EndFrame();
            rhi.WaitIdle();

            Assert.Equal(1, face.Rasterizations[1]);
            Assert.Equal(2, face.Rasterizations[2]);
            Assert.Equal(1, face.Rasterizations[3]);
            Assert.Equal(1, face.Rasterizations[4]);
            Assert.Equal(1, face.Rasterizations[5]);
        }
        finally
        {
            if (Directory.Exists(cache))
            {
                Directory.Delete(cache, recursive: true);
            }
        }
    }

    [Fact]
    public void ExternalGlyphDrawDoesNotPinAtlasEntriesAcrossAtlasPressure()
    {
        string cache = CreateShaderCacheDirectory();
        try
        {
            using D3D12RHIDevice rhi = CreateWarpDevice();
            using GpuDrawingDevice gpu = new(rhi, new DxcShaderCompiler(cacheDirectory: cache));
            using GpuDrawingTarget target = (GpuDrawingTarget)gpu.CreateTarget(TargetSize, TargetSize);
            using GpuDrawingTarget externalTarget = (GpuDrawingTarget)gpu.CreateTarget(TargetSize, TargetSize);
            ExternalAtlasPressureFace face = new();
            DrawingPositionedGlyph[] externalGlyphs =
            [
                new DrawingPositionedGlyph(1, Vector2.Zero, default),
                new DrawingPositionedGlyph(2, Vector2.Zero, default),
                new DrawingPositionedGlyph(3, Vector2.Zero, default),
                new DrawingPositionedGlyph(4, Vector2.Zero, default)
            ];
            DrawingGlyphRun externalRun = new(face, 8, externalGlyphs);
            IRHICommandList externalCommands = rhi.AcquireCommandList(RHIQueueType.Graphics);

            rhi.BeginFrame();
            using (GpuDrawingCanvas canvas = gpu.BeginDraw(externalTarget, externalCommands))
            {
                canvas.DrawGlyphRun(externalRun, Vector2.Zero, DrawingBrush.Solid(DrawingColor.White));
            }
            Assert.All(face.Rasterizations, count => Assert.Equal(0, count));
            rhi.Submit(externalCommands);
            rhi.EndFrame();
            rhi.WaitIdle();
            rhi.BeginFrame();

            for (uint glyphId = 1; glyphId <= 5; glyphId++)
            {
                DrawingGlyphRun run = new(face, 8,
                    [new DrawingPositionedGlyph(glyphId, new Vector2(8, 8), default)]);
                using GpuDrawingCanvas canvas = gpu.BeginDraw(target);
                canvas.DrawGlyphRun(run, Vector2.Zero, DrawingBrush.Solid(DrawingColor.White));
            }

            rhi.EndFrame();
            rhi.WaitIdle();

            Assert.Equal(0, face.Rasterizations[0]);
            for (int glyphId = 1; glyphId <= 5; glyphId++)
            {
                Assert.Equal(1, face.Rasterizations[glyphId]);
            }
            byte[] pixels = new byte[TargetSize * TargetSize * 4];
            Assert.True(target.TryReadPixels(pixels, TargetSize * 4));
            int drawnGlyph = (12 * TargetSize + 12) * 4;
            Assert.True(pixels[drawnGlyph + 3] > 220);
        }
        finally
        {
            if (Directory.Exists(cache))
            {
                Directory.Delete(cache, recursive: true);
            }
        }
    }

    private static void DrawOneAtlasGlyph(GpuDrawingDevice device, GpuDrawingTarget target,
        IDrawingFontFace face, DrawingGlyphMetrics metrics, uint glyphId)
    {
        DrawingGlyphRun run = new(face, 8, [new DrawingPositionedGlyph(glyphId, Vector2.Zero, metrics)]);
        using GpuDrawingCanvas canvas = device.BeginDraw(target);
        canvas.DrawGlyphRun(run, Vector2.Zero, DrawingBrush.Solid(DrawingColor.White));
    }

    [Fact]
    public void BeginDrawAndDispose_DoNotAllocateLargeStagingArraysPerFrame()
    {
        DrawingDisplayList list = new DrawingDisplayListBuilder()
            .FillRect(new DrawingRect(2, 2, 12, 12), DrawingBrush.Solid(DrawingColor.Blue))
            .Build();
        string cache = CreateShaderCacheDirectory();
        try
        {
            using D3D12RHIDevice rhi = CreateWarpDevice();
            using GpuDrawingDevice gpu = new(rhi, new DxcShaderCompiler(cacheDirectory: cache));
            using GpuDrawingTarget target = (GpuDrawingTarget)gpu.CreateTarget(TargetSize, TargetSize);
            rhi.BeginFrame();
            for (int i = 0; i < 10; i++)
            {
                using GpuDrawingCanvas warmup = gpu.BeginDraw(target);
                warmup.DrawDisplayList(list);
            }
            long before = GC.GetAllocatedBytesForCurrentThread();
            using (GpuDrawingCanvas canvas = gpu.BeginDraw(target))
            {
                canvas.DrawDisplayList(list);
            }

            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.True(allocated < 85_000, $"A single frame allocated {allocated:N0} managed bytes.");
            rhi.EndFrame();
            rhi.WaitIdle();
        }
        finally
        {
            if (Directory.Exists(cache))
            {
                Directory.Delete(cache, recursive: true);
            }
        }
    }

    [Fact]
    public void DisplayListReplay_HasNoSteadyStateManagedAllocations()
    {
        DrawingDisplayList list = new DrawingDisplayListBuilder()
            .FillRect(new DrawingRect(2, 2, 12, 12), DrawingBrush.Solid(DrawingColor.Blue))
            .FillRect(new DrawingRect(16, 16, 12, 12), DrawingBrush.Solid(DrawingColor.Green))
            .Build();
        string cache = CreateShaderCacheDirectory();
        try
        {
            using D3D12RHIDevice rhi = CreateWarpDevice();
            using GpuDrawingDevice gpu = new(rhi, new DxcShaderCompiler(cacheDirectory: cache));
            using GpuDrawingTarget target = (GpuDrawingTarget)gpu.CreateTarget(TargetSize, TargetSize);
            rhi.BeginFrame();
            using GpuDrawingCanvas canvas = gpu.BeginDraw(target);
            for (int i = 0; i < 30; i++)
            {
                canvas.DrawDisplayList(list);
            }

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++)
            {
                canvas.DrawDisplayList(list);
            }

            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(0, allocated);
            canvas.Dispose();
            rhi.EndFrame();
            rhi.WaitIdle();
        }
        finally
        {
            if (Directory.Exists(cache))
            {
                Directory.Delete(cache, recursive: true);
            }
        }
    }

    private static void DrawScene(IDrawingCanvas canvas, IDrawingImage image)
    {
        canvas.FillRect(new DrawingRect(2, 2, 15, 12), DrawingBrush.Solid(DrawingColor.Blue));
        Vector2[] concave = [new(22, 2), new(44, 2), new(44, 22), new(33, 14), new(22, 22)];
        canvas.FillPath(DrawingPath.CreatePolygon(concave), DrawingBrush.Solid(DrawingColor.Green));
        Vector2[] stroke = [new(4, 28), new(18, 38), new(6, 48)];
        canvas.StrokePath(DrawingPath.CreatePolyline(stroke), DrawingBrush.Solid(DrawingColor.Red), new DrawingStrokeStyle(3));
        DrawingGradientStop[] stops =
        [
            new(0, DrawingColor.Red),
            new(1, DrawingColor.Blue)
        ];
        canvas.FillRect(new DrawingRect(24, 28, 20, 12),
            DrawingBrush.LinearGradient(new Vector2(24, 28), new Vector2(44, 28), stops));
        canvas.DrawImage(image, new DrawingRect(0, 0, 2, 2), new DrawingRect(46, 28, 12, 12));
        VectorBuiltinFontFace font = new();
        DrawingGlyphRun text = new BasicDrawingTextShaper().Shape(
            "A".AsSpan(), new DrawingTextStyle(font, 10, DrawingColor.White));
        canvas.DrawGlyphRun(text, new Vector2(5, 61), DrawingBrush.Solid(DrawingColor.White));
    }

    private static void AssertPixelsClose(ReadOnlySpan<byte> expected, ReadOnlySpan<byte> actual)
    {
        Assert.Equal(expected.Length, actual.Length);
        int totalPixels = expected.Length / 4;
        int mismatchPixels = 0;
        for (int p = 0; p < totalPixels; p++)
        {
            int o = p * 4;
            bool close = Math.Abs(expected[o] - actual[o]) <= ComparisonTolerance
                && Math.Abs(expected[o + 1] - actual[o + 1]) <= ComparisonTolerance
                && Math.Abs(expected[o + 2] - actual[o + 2]) <= ComparisonTolerance
                && Math.Abs(expected[o + 3] - actual[o + 3]) <= ComparisonTolerance;
            if (!close)
            {
                mismatchPixels++;
            }
        }

        // Allow <= 3% diagonal edge pixels to differ between 4x4 software AA and 1-sample GPU triangle rasterization.
        int maxAllowed = (int)(totalPixels * 0.03);
        Assert.True(mismatchPixels <= maxAllowed,
            $"GPU vs Software rasterization differed on {mismatchPixels}/{totalPixels} pixels (max allowed {maxAllowed}).");
    }

    private static string Sample(ReadOnlySpan<byte> pixels, int x, int y)
    {
        int offset = (y * TargetSize + x) * 4;
        return $"{pixels[offset]},{pixels[offset + 1]},{pixels[offset + 2]},{pixels[offset + 3]}";
    }

    private static D3D12RHIDevice CreateWarpDevice() => new(new D3D12RHIOptions
    {
        InitialWidth = TargetSize,
        InitialHeight = TargetSize,
        AdapterPreference = RHIAdapterPreference.Software
    });

    private static string CreateShaderCacheDirectory()
    {
        string path = Path.Combine(Environment.CurrentDirectory, ".artifacts", "drawing-gpu-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private sealed class MissedMsdfFontFace : IDrawingFontFace
    {
        public int OutlineAttempts { get; private set; }
        public string FamilyName => "MsdfMissTest";
        public float UnitsPerEm => 8;
        public float Ascent => 8;
        public float Descent => 0;
        public float LineGap => 0;
        public bool TryGetGlyphId(int codePoint, out uint glyphId) { glyphId = (uint)codePoint; return true; }
        public DrawingGlyphMetrics GetGlyphMetrics(uint glyphId, float fontSize) => default;
        public bool TryGetGlyphOutline(uint glyphId, float fontSize, DrawingPathBuilder builder)
        {
            OutlineAttempts++;
            return false;
        }
    }

    private sealed class VariableOutlineGlyphFace : IDrawingVariableFontFace
    {
        public int VariableOutlineAttempts { get; private set; }
        public int NonVariableOutlineAttempts { get; private set; }
        public DrawingFontVariations? LastVariations { get; private set; }
        public string FamilyName => "VariableOutlineTest";
        public float UnitsPerEm => 8;
        public float Ascent => 8;
        public float Descent => 0;
        public float LineGap => 0;
        public bool TryGetGlyphId(int codePoint, out uint glyphId) { glyphId = 1; return true; }
        public DrawingGlyphMetrics GetGlyphMetrics(uint glyphId, float fontSize) => default;
        public DrawingGlyphMetrics GetGlyphMetrics(uint glyphId, float fontSize, DrawingFontVariations variations) =>
            new(fontSize, Vector2.Zero, new DrawingRect(0, 0, fontSize, fontSize));
        public bool TryGetGlyphOutline(uint glyphId, float fontSize, DrawingPathBuilder builder)
        {
            NonVariableOutlineAttempts++;
            return false;
        }
        public bool TryGetGlyphOutline(uint glyphId, float fontSize, DrawingFontVariations variations,
            DrawingPathBuilder builder)
        {
            VariableOutlineAttempts++;
            LastVariations = variations;
            builder.AddRect(new DrawingRect(0, 0, fontSize, fontSize));
            return true;
        }
    }

    private sealed class StaleGutterGlyphFace : IDrawingRasterFontFace
    {
        public DrawingFontRasterCapabilities RasterCapabilities =>
            DrawingFontRasterCapabilities.Hinting | DrawingFontRasterCapabilities.GrayscaleCoverage;
        public string FamilyName => "StaleGutterTest";
        public float UnitsPerEm => 8;
        public float Ascent => 8;
        public float Descent => 0;
        public float LineGap => 0;
        public bool TryGetGlyphId(int codePoint, out uint glyphId) { glyphId = (uint)codePoint; return true; }
        public DrawingGlyphMetrics GetGlyphMetrics(uint glyphId, float fontSize) =>
            glyphId == 1
                ? new DrawingGlyphMetrics(1022, Vector2.Zero, new DrawingRect(0, 0, 1022, 1022))
                : new DrawingGlyphMetrics(1, Vector2.Zero, new DrawingRect(0, 0, 1, 1));
        public bool TryGetGlyphOutline(uint glyphId, float fontSize, DrawingPathBuilder builder) => false;

        public bool TryRasterizeGlyph(uint glyphId, float fontSize, DrawingGlyphCacheVariant variant,
            out DrawingGlyphRaster raster)
        {
            if (variant.PixelFormat != DrawingPixelFormat.A8Unorm)
            {
                raster = default;
                return false;
            }

            int size = glyphId == 1 ? 1022 : 1;
            byte[] pixels = new byte[size * size];
            if (glyphId == 1)
            {
                Array.Fill(pixels, (byte)255);
            }

            raster = new DrawingGlyphRaster(pixels, new DrawingGlyphRasterInfo(
                size, size, size, DrawingPixelFormat.A8Unorm, DrawingAlphaMode.Premultiplied,
                Vector2.Zero, GetGlyphMetrics(glyphId, fontSize)));
            return true;
        }
    }

    private sealed class RasterAtlasGlyphFace : IDrawingRasterFontFace
    {
        public int ColorRasterizationsForGlyph10 { get; private set; }
        public int ColorMissRasterizationsForGlyph11 { get; private set; }
        public int CoverageRasterizationsForGlyph11 { get; private set; }
        public DrawingFontRasterCapabilities RasterCapabilities =>
            DrawingFontRasterCapabilities.Hinting | DrawingFontRasterCapabilities.GrayscaleCoverage |
            DrawingFontRasterCapabilities.PremultipliedColor;
        public string FamilyName => "AtlasTest";
        public float UnitsPerEm => 8;
        public float Ascent => 8;
        public float Descent => 0;
        public float LineGap => 0;
        public bool TryGetGlyphId(int codePoint, out uint glyphId) { glyphId = (uint)codePoint; return true; }
        public DrawingGlyphMetrics GetGlyphMetrics(uint glyphId, float fontSize) =>
            new(fontSize, Vector2.Zero, new DrawingRect(0, 0, 8, 8));
        public bool TryGetGlyphOutline(uint glyphId, float fontSize, DrawingPathBuilder builder) => false;

        public bool TryRasterizeGlyph(uint glyphId, float fontSize, DrawingGlyphCacheVariant variant,
            out DrawingGlyphRaster raster)
        {
            if (variant.PixelFormat == DrawingPixelFormat.Rgba8Unorm)
            {
                if (glyphId == 10)
                {
                    ColorRasterizationsForGlyph10++;
                    byte[] pixels = new byte[8 * 8 * 4];
                    for (int i = 0; i < pixels.Length; i += 4)
                    {
                        pixels[i + 1] = 255;
                        pixels[i + 3] = 255;
                    }
                    raster = new DrawingGlyphRaster(pixels, new DrawingGlyphRasterInfo(
                        8, 8, 8 * 4, DrawingPixelFormat.Rgba8Unorm, DrawingAlphaMode.Premultiplied,
                        Vector2.Zero, GetGlyphMetrics(glyphId, fontSize)));
                    return true;
                }
                if (glyphId == 11)
                {
                    ColorMissRasterizationsForGlyph11++;
                }
                raster = default;
                return false;
            }

            if (glyphId == 11)
            {
                CoverageRasterizationsForGlyph11++;
                byte[] coverage = new byte[8 * 8];
                Array.Fill(coverage, (byte)255);
                raster = new DrawingGlyphRaster(coverage, new DrawingGlyphRasterInfo(
                    8, 8, 8, DrawingPixelFormat.A8Unorm, DrawingAlphaMode.Premultiplied,
                    Vector2.Zero, GetGlyphMetrics(glyphId, fontSize)));
                return true;
            }

            raster = default;
            return false;
        }
    }

    private sealed class WhitespaceAtlasGlyphFace : IDrawingRasterFontFace
    {
        public int VisibleRasterizations { get; private set; }
        public int WhitespaceColorRasterizations { get; private set; }
        public int WhitespaceCoverageRasterizations { get; private set; }
        public int WhitespaceMsdfRasterizations { get; private set; }
        public int FailedOutlineAttempts { get; private set; }
        public int EmptyOutlineAttempts { get; private set; }

        public DrawingFontRasterCapabilities RasterCapabilities =>
            DrawingFontRasterCapabilities.Hinting | DrawingFontRasterCapabilities.GrayscaleCoverage |
            DrawingFontRasterCapabilities.PremultipliedColor;
        public string FamilyName => "WhitespaceAtlasTest";
        public float UnitsPerEm => 8;
        public float Ascent => 8;
        public float Descent => 0;
        public float LineGap => 0;
        public bool TryGetGlyphId(int codePoint, out uint glyphId) { glyphId = (uint)codePoint; return true; }
        public DrawingGlyphMetrics GetGlyphMetrics(uint glyphId, float fontSize) =>
            new(fontSize, Vector2.Zero, glyphId is 2 or 3 ? default : new DrawingRect(0, 0, 8, 8));

        public bool TryGetGlyphOutline(uint glyphId, float fontSize, DrawingPathBuilder builder)
        {
            if (glyphId == 2)
            {
                FailedOutlineAttempts++;
                return false;
            }

            if (glyphId == 3)
            {
                EmptyOutlineAttempts++;
                return true;
            }

            return false;
        }

        public DrawingGlyphRaster? GenerateMsdf(
            IDrawingFontFace fontFace,
            uint glyphId,
            DrawingFontVariations variations)
        {
            if (glyphId is 2 or 3)
            {
                WhitespaceMsdfRasterizations++;
            }

            return null;
        }

        public bool TryRasterizeGlyph(uint glyphId, float fontSize, DrawingGlyphCacheVariant variant,
            out DrawingGlyphRaster raster)
        {
            if (variant.PixelFormat == DrawingPixelFormat.Rgba8Unorm && glyphId == 1)
            {
                VisibleRasterizations++;
                byte[] pixels = new byte[8 * 8 * 4];
                for (int i = 0; i < pixels.Length; i += 4)
                {
                    pixels[i] = 255;
                    pixels[i + 3] = 255;
                }

                raster = new DrawingGlyphRaster(pixels, new DrawingGlyphRasterInfo(
                    8, 8, 8 * 4, DrawingPixelFormat.Rgba8Unorm, DrawingAlphaMode.Premultiplied,
                    Vector2.Zero, GetGlyphMetrics(glyphId, fontSize)));
                return true;
            }

            if (glyphId is 2 or 3)
            {
                if (variant.PixelFormat == DrawingPixelFormat.Rgba8Unorm)
                {
                    WhitespaceColorRasterizations++;
                }
                else
                {
                    WhitespaceCoverageRasterizations++;
                }
            }

            raster = default;
            return false;
        }
    }

    private sealed class LargeCoverageAtlasFace : IDrawingRasterFontFace
    {
        public int[] Rasterizations { get; } = new int[6];
        public DrawingFontRasterCapabilities RasterCapabilities =>
            DrawingFontRasterCapabilities.Hinting | DrawingFontRasterCapabilities.GrayscaleCoverage;
        public string FamilyName => "LargeAtlasTest";
        public float UnitsPerEm => 1;
        public float Ascent => 1;
        public float Descent => 0;
        public float LineGap => 0;
        public bool TryGetGlyphId(int codePoint, out uint glyphId) { glyphId = (uint)codePoint; return true; }
        public DrawingGlyphMetrics GetGlyphMetrics(uint glyphId, float fontSize) =>
            new(fontSize, Vector2.Zero, new DrawingRect(0, 0, fontSize, fontSize));
        public bool TryGetGlyphOutline(uint glyphId, float fontSize, DrawingPathBuilder builder) => false;

        public bool TryRasterizeGlyph(uint glyphId, float fontSize, DrawingGlyphCacheVariant variant,
            out DrawingGlyphRaster raster)
        {
            if (variant.PixelFormat != DrawingPixelFormat.A8Unorm || glyphId >= Rasterizations.Length)
            {
                raster = default;
                return false;
            }

            Rasterizations[(int)glyphId]++;
            byte[] coverage = new byte[500 * 500];
            Array.Fill(coverage, (byte)255);
            raster = new DrawingGlyphRaster(coverage, new DrawingGlyphRasterInfo(
                500, 500, 500, DrawingPixelFormat.A8Unorm, DrawingAlphaMode.Premultiplied,
                Vector2.Zero, GetGlyphMetrics(glyphId, fontSize)));
            return true;
        }
    }

    private sealed class ExternalAtlasPressureFace : IDrawingRasterFontFace
    {
        public int[] Rasterizations { get; } = new int[6];
        public DrawingFontRasterCapabilities RasterCapabilities =>
            DrawingFontRasterCapabilities.Hinting | DrawingFontRasterCapabilities.GrayscaleCoverage;
        public string FamilyName => "ExternalAtlasPressureTest";
        public float UnitsPerEm => 8;
        public float Ascent => 8;
        public float Descent => 0;
        public float LineGap => 0;
        public bool TryGetGlyphId(int codePoint, out uint glyphId) { glyphId = (uint)codePoint; return true; }
        public DrawingGlyphMetrics GetGlyphMetrics(uint glyphId, float fontSize) =>
            new(fontSize, Vector2.Zero, default);
        public bool TryGetGlyphOutline(uint glyphId, float fontSize, DrawingPathBuilder builder) => false;

        public bool TryRasterizeGlyph(uint glyphId, float fontSize, DrawingGlyphCacheVariant variant,
            out DrawingGlyphRaster raster)
        {
            if (variant.PixelFormat != DrawingPixelFormat.A8Unorm || glyphId >= Rasterizations.Length)
            {
                raster = default;
                return false;
            }

            Rasterizations[(int)glyphId]++;
            byte[] coverage = new byte[500 * 500];
            Array.Fill(coverage, (byte)255);
            raster = new DrawingGlyphRaster(coverage, new DrawingGlyphRasterInfo(
                500, 500, 500, DrawingPixelFormat.A8Unorm, DrawingAlphaMode.Premultiplied,
                Vector2.Zero, GetGlyphMetrics(glyphId, fontSize)));
            return true;
        }
    }
}
