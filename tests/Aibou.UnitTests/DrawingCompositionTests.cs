using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Drawing;
using Aibou.Drawing.Gpu;
using Aibou.Drawing.Software;
using Aibou.Platform;
using Aibou.Rendering;
using Aibou.RHI;
using Aibou.RHI.WebGpu;
using Aibou.Surfaces;
using Xunit;
using Xunit.Abstractions;

namespace Aibou.UnitTests;

[Collection("AllocationGate")]
public sealed class DrawingCompositionTests
{
    private readonly ITestOutputHelper _output;

    public DrawingCompositionTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public void GpuDrawing_UsesTypedResourceLayoutAndWarmsWithoutBindingAllocations()
    {
        var bridge = new NullWebGpuBridge();
        using WebGpuRHIDevice rhi = new(new WebGpuRHIOptions { Bridge = bridge });
        using GpuDrawingDevice drawingDevice = new(rhi, new PrecompiledWgslShaderCompiler());
        using GpuDrawingTarget target = (GpuDrawingTarget)drawingDevice.CreateTarget(32, 32);
        using IDrawingImage image = drawingDevice.CreateImage(
            1, 1, DrawingPixelFormat.Rgba8Unorm, DrawingAlphaMode.Premultiplied, [255, 255, 255, 255]);

        using GpuDrawingCanvas canvas = drawingDevice.BeginDraw(target);
        DrawingRect sourceRect = new(0, 0, 1, 1);
        DrawingRect imageRect = new(0, 0, 8, 8);
        DrawingRect solidRect = new(8, 0, 8, 8);
        DrawingBrush solidBrush = DrawingBrush.Solid(DrawingColor.Red);
        void DrawFrame()
        {
            canvas.FillRect(solidRect, solidBrush);
            canvas.DrawImage(image, sourceRect, imageRect);
        }
        int pipelinesBeforeDraw = bridge.PipelinesCreated;
        DrawFrame();
        Assert.Equal(1, bridge.PipelinesCreated - pipelinesBeforeDraw);

        RHIGraphicsPipelineDesc desc = Assert.IsType<RHIGraphicsPipelineDesc>(bridge.LastGraphicsPipelineDesc);
        RHIShaderLayout layout = Assert.IsType<RHIShaderLayout>(desc.ShaderLayout);
        Assert.Equal(160u, layout.GetBinding(0, 0).ByteSize);
        Assert.Equal(RHIBindingKind.Texture2D, layout.GetBinding(1, 0).Kind);
        Assert.Equal(RHIBindingSamplerType.Filtering, layout.GetBinding(1, 1).SamplerType);

        AllocationGate.AssertZeroAllocation(DrawFrame, warmupFrames: 20, measuredFrames: 60);
        Assert.Equal(1, bridge.PipelinesCreated - pipelinesBeforeDraw);

        const int bindingSamples = 1000;
        Stopwatch stopwatch = Stopwatch.StartNew();
        for (int i = 0; i < bindingSamples; i++)
        {
            DrawFrame();
        }
        stopwatch.Stop();
        _output.WriteLine($"Typed drawing binding path: {stopwatch.Elapsed.TotalMilliseconds * 1_000_000 / bindingSamples:F1} ns/draw over {bindingSamples} warm calls.");
    }

    [Fact]
    public void DisplayListCacheReusesCurvedPathMeshesAcrossTransformsAndEvictsExplicitly()
    {
        using DrawingDisplayListCache cache = new() { MaxEntries = 1 };
        using SoftwareDrawingDevice device = new() { DisplayListCache = cache };
        using SoftwareDrawingTarget target = (SoftwareDrawingTarget)device.CreateTarget(64, 32);
        DrawingPath curvedPath = new DrawingPathBuilder()
            .MoveTo(new Vector2(1, 1))
            .CubicTo(new Vector2(8, 0), new Vector2(12, 12), new Vector2(20, 8))
            .LineTo(new Vector2(1, 12))
            .Close()
            .Build();
        DrawingDisplayList curvedList = new DrawingDisplayListBuilder()
            .FillPath(curvedPath, DrawingBrush.Solid(DrawingColor.Red))
            .StrokePath(curvedPath, DrawingBrush.Solid(DrawingColor.White), new DrawingStrokeStyle(1.5f))
            .Build();

        using (SoftwareDrawingCanvas canvas = device.BeginDraw(target))
        {
            canvas.DrawDisplayList(curvedList);
            canvas.Translate(24, 0);
            canvas.DrawDisplayList(curvedList);
        }

        Assert.Equal(1, cache.CacheMisses);
        Assert.Equal(1, cache.CacheHits);
        Assert.Equal(2, cache.TessellationCount);
        Assert.True(target.Image.Buffer.Span[2 * target.Image.RowStrideBytes + 6 * 4 + 3] > 0);
        Assert.True(target.Image.Buffer.Span[2 * target.Image.RowStrideBytes + 30 * 4 + 3] > 0);

        DrawingDisplayList secondList = new DrawingDisplayListBuilder()
            .FillPath(DrawingPath.CreateEllipse(new DrawingEllipse(new Vector2(4, 4), 3, 3)), DrawingBrush.Solid(DrawingColor.Blue))
            .Build();
        using (SoftwareDrawingCanvas canvas = device.BeginDraw(target))
        {
            canvas.DrawDisplayList(secondList);
        }

        Assert.Equal(1, cache.EntryCount);
        Assert.False(cache.Evict(curvedList));
        Assert.True(cache.Evict(secondList));
        Assert.Equal(0, cache.EntryCount);

        cache.MaxEntries = 2;
        using (SoftwareDrawingCanvas canvas = device.BeginDraw(target))
        {
            canvas.DrawDisplayList(curvedList);
        }
        cache.Clear();
        Assert.Equal(0, cache.EntryCount);
    }

    [Fact]
    public void SoftwareDrawingSurfaceRendersInPlaceSkipsCleanFramesAndUploadsOnlyDirtyBounds()
    {
        var bridge = new NullWebGpuBridge();
        using WebGpuRHIDevice rhi = new(new WebGpuRHIOptions { Bridge = bridge });
        using SurfaceGpuUploader uploader = new(rhi);
        using SoftwareDrawingDevice device = new();
        using SoftwareDrawingSurface surface = new(device, new SurfaceId(501), "drawing-cpu", 64, 32);
        Assert.True(MemoryMarshal.TryGetArray(surface.WritableRgba8Memory, out ArraySegment<byte> surfaceBuffer));
        Assert.True(MemoryMarshal.TryGetArray(surface.Target.Image.Buffer, out ArraySegment<byte> targetBuffer));
        Assert.Same(surfaceBuffer.Array, targetBuffer.Array);

        int draws = 0;
        Assert.True(surface.Render(canvas =>
        {
            draws++;
            canvas.FillRect(new DrawingRect(4, 3, 8, 4), DrawingBrush.Solid(DrawingColor.CornflowerBlue));
        }));
        Assert.False(surface.NeedsRedraw);
        Assert.False(surface.Render(_ => draws++));
        Assert.Equal(1, draws);

        _ = uploader.Sync(surface);
        long fullSurfaceUpload = 64L * 32 * 4;
        Assert.Equal(fullSurfaceUpload, uploader.TotalUploadedBytes);

        surface.Invalidate();
        Assert.True(surface.Render(canvas =>
            canvas.FillRect(new DrawingRect(20, 10, 8, 4), DrawingBrush.Solid(DrawingColor.White))));
        Assert.False(surface.NeedsRedraw);
        _ = uploader.Sync(surface);

        Assert.Equal(fullSurfaceUpload + (8L * 4 * 4), uploader.TotalUploadedBytes);
        Assert.True(uploader.TotalUploadedBytes - fullSurfaceUpload < fullSurfaceUpload);
        Assert.Equal(2L, uploader.TotalRegionUploads);
    }

    [Fact]
    public void GpuDrawingSurfaceRoutesInputAndUploaderUsesTextureWithoutCpuReadback()
    {
        var bridge = new NullWebGpuBridge();
        using WebGpuRHIDevice rhi = new(new WebGpuRHIOptions { Bridge = bridge });
        using GpuDrawingDevice drawingDevice = new(rhi, new PrecompiledWgslShaderCompiler());
        using GpuDrawingSurface surface = new(drawingDevice, new SurfaceId(502), "drawing-gpu", 48, 24);
        using SurfaceGpuUploader uploader = new(rhi);

        int pointerEvents = 0;
        int keyEvents = 0;
        int textEvents = 0;
        surface.PointerEventHandler = _ => pointerEvents++;
        surface.KeyEventHandler = _ => keyEvents++;
        surface.TextInputHandler = _ => textEvents++;
        SurfaceCompositor compositor = new();
        compositor.AddLayer(new SurfaceLayer(surface, Vector2.Zero, new Vector2(48, 24)));
        Assert.True(compositor.DispatchPointer2D(new Vector2(8, 6), SurfacePointerEventKind.Down));
        Assert.Same(surface, compositor.FocusedSurface);
        Assert.True(compositor.DispatchKey(new SurfaceKeyEvent(KeyCode.A, true)));
        Assert.True(compositor.DispatchTextInput(new SurfaceTextInputEvent("a")));
        Assert.True(pointerEvents > 0);
        Assert.Equal(1, keyEvents);
        Assert.Equal(1, textEvents);

        Assert.True(surface.Render(canvas => canvas.Clear(DrawingColor.Transparent)));
        Assert.False(surface.NeedsRedraw);
        Assert.False(surface.Render(_ => throw new InvalidOperationException("A clean surface must skip drawing.")));
        Assert.True(surface.HasGpuTexture);
        Assert.True(surface.ReadRgba8Pixels().IsEmpty);
        RHITextureHandle texture = uploader.Sync(surface);
        Assert.Equal(new RHITextureHandle(surface.GpuTextureId), texture);
        Assert.Equal(0L, uploader.TotalRegionUploads);
        Assert.Equal(0L, uploader.TotalUploadedBytes);
        Assert.False(uploader.TryGetTexture(surface.Id, out _));
        AllocationGate.AssertZeroAllocation(() => _ = uploader.Sync(surface));
    }

    [Fact]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000", Justification = "The host-owned WebGPU device disposes its bridge during host shutdown.")]
    public void HostExtensions_UseSoftwareDrawing_And_UseGpuDrawing_RegisterDeviceAndSurfaceFactory()
    {
        using var swHost = Aibou.Core.Hosting.AibouHostBuilder.Create()
            .UseSoftwareDrawing()
            .Build();
        IDrawingDevice swDevice = swHost.Services.GetRequiredService<IDrawingDevice>();
        IDrawingSurfaceFactory swFactory = swHost.Services.GetRequiredService<IDrawingSurfaceFactory>();
        Assert.IsType<SoftwareDrawingDevice>(swDevice);
        using IDrawingTarget swTarget = swDevice.CreateTarget(16, 16);
        using (IDrawingCanvas canvas = swDevice.BeginDraw(swTarget))
        {
            canvas.Clear(DrawingColor.White);
        }

        using IDrawingSurface swSurface = swFactory.CreateSurface(new SurfaceId(601), "sw-di", 16, 16);
        Assert.True(swSurface.Render(c => c.Clear(DrawingColor.White)));
        Assert.False(swSurface.NeedsRedraw);

        var bridge = new NullWebGpuBridge();
        using var gpuHost = Aibou.Core.Hosting.AibouHostBuilder.Create()
            .AddSingleton<IRHIDevice>(_ => new WebGpuRHIDevice(new WebGpuRHIOptions { Bridge = bridge }))
            .AddSingleton<IShaderCompiler>(_ => new PrecompiledWgslShaderCompiler())
            .UseGpuDrawing()
            .Build();
        IDrawingDevice gpuDevice = gpuHost.Services.GetRequiredService<IDrawingDevice>();
        IDrawingSurfaceFactory gpuFactory = gpuHost.Services.GetRequiredService<IDrawingSurfaceFactory>();
        Assert.IsType<GpuDrawingDevice>(gpuDevice);
        using IDrawingSurface gpuSurface = gpuFactory.CreateSurface(new SurfaceId(602), "gpu-di", 16, 16);
        Assert.True(gpuSurface.Render(c => c.Clear(DrawingColor.Transparent)));
        Assert.False(gpuSurface.NeedsRedraw);
    }
}
