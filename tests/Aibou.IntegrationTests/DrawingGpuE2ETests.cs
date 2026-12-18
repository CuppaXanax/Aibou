using System.Numerics;
using Aibou.Drawing;
using Aibou.Drawing.Gpu;
using Aibou.Drawing.Software;
using Aibou.Rhi;
using Aibou.Rhi.D3D12;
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
    public void DrawingOperationsAndWrappedTexture_MatchSoftwareOutput()
    {
        string cache = CreateShaderCacheDirectory();
        try
        {
            using D3D12RhiDevice rhi = CreateWarpDevice();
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

            RhiTextureHandle external = rhi.CreateTexture(new RhiTextureDesc(TargetSize, TargetSize,
                RhiFormat.R8G8B8A8_UNorm, RhiTextureUsage.RenderTarget | RhiTextureUsage.ShaderResource | RhiTextureUsage.CopySrc));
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
        Assert.True(DrawingShaders.TryGetArtifact(DrawingShaders.Fill, (ShaderLanguage)0, out GeneratedShaderArtifact? first));
        Assert.False(string.IsNullOrWhiteSpace(first!.Source));
        Assert.True(DrawingShaders.TryGetArtifact(DrawingShaders.Fill, (ShaderLanguage)1, out GeneratedShaderArtifact? second));
        Assert.False(string.IsNullOrWhiteSpace(second!.Source));

        string cache = CreateShaderCacheDirectory();
        try
        {
            using D3D12RhiDevice rhi = CreateWarpDevice();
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
            using D3D12RhiDevice rhi = CreateWarpDevice();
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
            using D3D12RhiDevice rhi = CreateWarpDevice();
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

    [Fact]
    public void RadialGradient_IsEvaluatedPerPixelOnGpu()
    {
        string cache = CreateShaderCacheDirectory();
        try
        {
            using D3D12RhiDevice rhi = CreateWarpDevice();
            using GpuDrawingDevice gpu = new(rhi, new DxcShaderCompiler(cacheDirectory: cache));
            using GpuDrawingTarget target = (GpuDrawingTarget)gpu.CreateTarget(TargetSize, TargetSize);
            DrawingGradientStop[] stops = [new(0, DrawingColor.Red), new(1, DrawingColor.Blue)];
            rhi.BeginFrame();
            using (GpuDrawingCanvas canvas = gpu.BeginDraw(target))
            {
                canvas.Clear(DrawingColor.Transparent);
                canvas.FillRect(new DrawingRect(0, 0, TargetSize, TargetSize),
                    DrawingBrush.RadialGradient(new Vector2(32, 32), 28, stops));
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
            using D3D12RhiDevice rhi = CreateWarpDevice();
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
            using D3D12RhiDevice rhi = CreateWarpDevice();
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
    public void BeginDrawAndDispose_DoNotAllocateLargeStagingArraysPerFrame()
    {
        DrawingDisplayList list = new DrawingDisplayListBuilder()
            .FillRect(new DrawingRect(2, 2, 12, 12), DrawingBrush.Solid(DrawingColor.Blue))
            .Build();
        string cache = CreateShaderCacheDirectory();
        try
        {
            using D3D12RhiDevice rhi = CreateWarpDevice();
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
            using D3D12RhiDevice rhi = CreateWarpDevice();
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

    private static D3D12RhiDevice CreateWarpDevice() => new(new D3D12RhiOptions
    {
        InitialWidth = TargetSize,
        InitialHeight = TargetSize,
        AdapterPreference = RhiAdapterPreference.Software
    });

    private static string CreateShaderCacheDirectory()
    {
        string path = Path.Combine(Environment.CurrentDirectory, ".artifacts", "drawing-gpu-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }
}
