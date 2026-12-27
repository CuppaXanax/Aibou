using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using Aibou.Core.Hosting;
using Aibou.Drawing;
using Aibou.Drawing.Gpu;
using Aibou.Drawing.Software;
using Aibou.Rendering;
using Aibou.RHI;
using Aibou.RHI.D3D12;
using Aibou.Surfaces;

namespace Aibou.Benchmarks;

/// <summary>CPU and GPU vector drawing benchmark suite.</summary>
public static class DrawingBenchmarkRunner
{
    private const int Width = 640;
    private const int Height = 400;
    private const int CpuTargetWidth = 160;
    private const int CpuTargetHeight = 100;
    private const int CpuIterations = 12;
    private const int GpuFrames = 30;

    public static void Run()
    {
        Console.WriteLine($"=== Aibou.Drawing Benchmark (.NET {Environment.Version}) ===");
        Console.WriteLine($"{"Scenario",-43} | {"CPU ms",9} | {"GPU ms",9} | {"Throughput",17} | {"Alloc",10}");
        Console.WriteLine(new string('-', 104));

        DrawingPath path = CreateBezierPath();
        DrawingDisplayList list = CreateArtwork(path);
        RunCpuGeometry(path, list);
        RunSoftwareRasterBenchmarks(list);
        RunBitmapBenchmarks();
        RunGpuBenchmarks(list);
    }

    private static void RunCpuGeometry(DrawingPath path, DrawingDisplayList list)
    {
        Measure("Path flattening (cubic Béziers)", CpuIterations, () =>
        {
            long points = 0;
            for (int i = 0; i < CpuIterations; i++)
            {
                foreach (DrawingContour contour in DrawingPathFlattener.Flatten(path, 0.2f))
                {
                    points += contour.Span.Length;
                }
            }

            return points;
        }, "points/s");

        Measure("Fill + stroke tessellation (uncached)", 30, () =>
        {
            long triangles = 0;
            for (int i = 0; i < 30; i++)
            {
                triangles += DrawingPathTessellator.TessellateFill(path).Indices.Length / 3;
                triangles += DrawingPathTessellator.TessellateStroke(path, new DrawingStrokeStyle(5)).Indices.Length / 3;
            }
            return triangles;
        }, "triangles/s");

        DrawingPath cachePath = new DrawingPathBuilder()
            .MoveTo(new Vector2(8, 26))
            .CubicTo(new Vector2(20, 2), new Vector2(42, 48), new Vector2(58, 18))
            .Build();
        DrawingDisplayList cacheList = new DrawingDisplayListBuilder()
            .StrokePath(cachePath, DrawingBrush.Solid(new DrawingColor(0.35f, 0.8f, 1f)),
                new DrawingStrokeStyle(3, DrawingLineCap.Round))
            .Build();
        using DrawingDisplayListCache cache = new();
        using SoftwareDrawingDevice device = new() { DisplayListCache = cache };
        using SoftwareDrawingTarget target = (SoftwareDrawingTarget)device.CreateTarget(64, 48);
        using (SoftwareDrawingCanvas warm = device.BeginDraw(target))
        {
            warm.DrawDisplayList(cacheList);
        }

        for (int i = 0; i < 8; i++)
        {
            using SoftwareDrawingCanvas warm = device.BeginDraw(target);
            warm.DrawDisplayList(cacheList);
        }
        Measure("Fill + stroke tessellation (cached replay)", CpuIterations, () =>
        {
            using SoftwareDrawingCanvas canvas = device.BeginDraw(target);
            for (int i = 0; i < CpuIterations; i++)
            {
                canvas.DrawDisplayList(cacheList);
            }

            return CpuIterations;
        }, "replays/s");

        DrawingPathMeasurer measurer = new(path, 0.2f);
        Measure("Path measurement + progressive trim", CpuIterations, () =>
        {
            long vertices = 0;
            for (int i = 0; i < CpuIterations; i++)
            {
                float fraction = (i + 1f) / CpuIterations;
                vertices += measurer.Trim(0, measurer.TotalLength * fraction).Points.Length;
            }
            return vertices;
        }, "points/s");

        DrawingStrokeStyle stroke = new(7, DrawingLineCap.Round, DrawingLineJoin.Round);
        Measure("Geometry fill + stroke hit testing", CpuIterations * 80, () =>
        {
            long hits = 0;
            for (int i = 0; i < CpuIterations * 80; i++)
            {
                Vector2 point = new((i * 37 % 640), (i * 71 % 400));
                if (DrawingPathHitTester.HitTestFill(path, point))
                {
                    hits++;
                }

                if (DrawingPathHitTester.HitTestStroke(path, point, stroke))
                {
                    hits++;
                }
            }
            return hits;
        }, "tests/s");
    }

    private static void RunSoftwareRasterBenchmarks(DrawingDisplayList list)
    {
        using DrawingDisplayListCache cache = new();
        using SoftwareDrawingDevice device = new() { DisplayListCache = cache };
        using SoftwareDrawingTarget target = (SoftwareDrawingTarget)device.CreateTarget(CpuTargetWidth, CpuTargetHeight);
        using (SoftwareDrawingCanvas warm = device.BeginDraw(target))
        {
            warm.DrawDisplayList(list);
        }

        Measure("Software raster (paths, gradients, layers, text)", 1, () =>
        {
            for (int i = 0; i < 1; i++)
            {
                using SoftwareDrawingCanvas canvas = device.BeginDraw(target);
                canvas.DrawDisplayList(list);
            }
            return (long)CpuTargetWidth * CpuTargetHeight;
        }, "pixels/s");

        DrawingDisplayList replayList = CreateReplayList();
        using SoftwareDrawingCanvas replay = device.BeginDraw(target);
        replay.DrawDisplayList(replayList);
        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < CpuIterations; i++)
        {
            replay.DrawDisplayList(replayList);
        }

        double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        long allocated = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
        Print("Warmed display-list replay (Software)", ms / CpuIterations, 0,
            CpuIterations / (ms / 1000), $"{allocated:N0} B");
    }

    private static void RunBitmapBenchmarks()
    {
        using SoftwareDrawingDevice device = new();
        const int bitmapSize = 512;
        byte[] pixels = new byte[bitmapSize * bitmapSize * 4];
        for (int y = 0; y < bitmapSize; y++)
        {
            for (int x = 0; x < bitmapSize; x++)
            {
                int offset = (y * bitmapSize + x) * 4;
                pixels[offset] = (byte)(x & 255);
                pixels[offset + 1] = (byte)(y & 255);
                pixels[offset + 2] = (byte)((x + y) & 255);
                pixels[offset + 3] = 255;
            }
        }

        using IDrawingImage image = device.CreateImage(bitmapSize, bitmapSize, DrawingPixelFormat.Rgba8Unorm,
            DrawingAlphaMode.Premultiplied, pixels);
        using SoftwareDrawingTarget target = (SoftwareDrawingTarget)device.CreateTarget(bitmapSize, bitmapSize);
        using SoftwareDrawingCanvas canvas = device.BeginDraw(target);
        DrawingRect rect = new(0, 0, bitmapSize, bitmapSize);
        canvas.FillRect(rect, DrawingBrush.Solid(new DrawingColor(0.1f, 0.5f, 0.9f, 0.35f)));

        long bytes = (long)bitmapSize * bitmapSize * 4 * CpuIterations;
        long before = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < CpuIterations; i++)
        {
            canvas.DrawImage(image, rect, rect, 0.92f);
        }

        double blitMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        long allocations = GC.GetAllocatedBytesForCurrentThread() - before;
        Print("Software bitmap blit + pixel blending", blitMs / CpuIterations, 0,
            bytes / (blitMs / 1000) / (1024 * 1024), $"{allocations:N0} B", "MB/s");
    }

    private static void RunGpuBenchmarks(DrawingDisplayList list)
    {
        bool useWarp = Environment.GetEnvironmentVariable("AIBOU_DRAWING_WARP") == "1";
        try
        {
            using IAibouHost host = AibouHostBuilder.Create()
                .UseD3D12RHI(options =>
                {
                    options.InitialWidth = Width;
                    options.InitialHeight = Height;
                    if (useWarp)
                    {
                        options.AdapterPreference = RHIAdapterPreference.Software;
                        options.EnableDebugLayer = true;
                    }
                })
                .Build();
            host.Start();

            IRHIDevice device = host.Services.GetRequiredService<IRHIDevice>();
            using GpuDrawingDevice drawing = new(device, host.Services.GetRequiredService<IShaderCompiler>());
            using DrawingDisplayListCache gpuCache = new();
            drawing.DisplayListCache = gpuCache;
            using GpuDrawingTarget target = (GpuDrawingTarget)drawing.CreateTarget(Width, Height);

            DrawingDisplayList replayList = CreateReplayList();
            void ReplayOneFrame(int iterations, out double cpuMilliseconds, out double gpuMilliseconds, out long allocatedBytes)
            {
                device.BeginFrame();
                bool frameEnded = false;
                cpuMilliseconds = 0;
                gpuMilliseconds = 0;
                allocatedBytes = 0;
                try
                {
                    IRHICommandList commands = device.AcquireCommandList(RHIQueueType.Graphics);
                    commands.BeginProfileScope("DrawingGpuReplay");
                    long beforeAlloc = GC.GetAllocatedBytesForCurrentThread();
                    long startCpu = Stopwatch.GetTimestamp();
                    using (GpuDrawingCanvas canvas = drawing.BeginDraw(target, commands))
                    {
                        for (int i = 0; i < iterations; i++)
                        {
                            canvas.DrawDisplayList(replayList);
                        }
                    }
                    cpuMilliseconds = Stopwatch.GetElapsedTime(startCpu).TotalMilliseconds;
                    allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - beforeAlloc;
                    commands.EndProfileScope();
                    device.Submit(commands);
                    device.EndFrame();
                    frameEnded = true;
                    device.Present();
                    ReadOnlySpan<GpuPassTiming> timings = device.GetLastGpuPassTimings();
                    gpuMilliseconds = 0;
                    for (int i = 0; i < timings.Length; i++)
                    {
                        if (timings[i].Name == "DrawingGpuReplay")
                        {
                            gpuMilliseconds += timings[i].DurationMs;
                        }
                    }
                }
                catch
                {
                    if (!frameEnded)
                    {
                        try
                        { device.EndFrame(); }
                        catch
                        {
                            // Preserve the original frame exception even when cleanup also fails.
                        }
                    }
                    try
                    { device.WaitIdle(); }
                    catch
                    {
                        // A lost device may not drain; rethrow the frame failure below.
                    }
                    throw;
                }
            }

            // Warm up past FrameLatency (3) so GPU timestamp readback slots are populated.
            for (int w = 0; w < 6; w++)
            {
                ReplayOneFrame(1, out _, out _, out _);
            }

            double totalCpu = 0;
            double totalGpu = 0;
            int gpuSamples = 0;
            long totalAlloc = 0;
            for (int i = 0; i < GpuFrames; i++)
            {
                ReplayOneFrame(1, out double cpuMs, out double gpuMs, out long alloc);
                totalCpu += cpuMs;
                if (gpuMs > 0)
                {
                    totalGpu += gpuMs;
                    gpuSamples++;
                }
                totalAlloc += alloc;
            }
            device.WaitIdle();
            double avgCpuMs = totalCpu / GpuFrames;
            double avgGpuMs = gpuSamples > 0 ? totalGpu / gpuSamples : 0;
            double throughput = avgGpuMs > 0 ? 1000.0 / avgGpuMs : (avgCpuMs > 0 ? 1000.0 / avgCpuMs : 0);
            Print("Warmed display-list replay (GPU)", avgCpuMs,
                avgGpuMs, throughput,
                $"{totalAlloc:N0} B", "replays/s");
            RunSurfaceUploadBenchmark(device);
        }
        catch (Exception ex) when (!useWarp)
        {
            Console.WriteLine($"GPU drawing benchmarks skipped (set AIBOU_DRAWING_WARP=1 for WARP): {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static void RunSurfaceUploadBenchmark(IRHIDevice device)
    {
        using SoftwareDrawingDevice software = new();
        using SoftwareDrawingSurface surface = new(software, new SurfaceId(9921), "DrawingUploadBench", 512, 512);
        using SurfaceGpuUploader uploader = new(device);
        surface.Render(canvas => canvas.Clear(new DrawingColor(0.04f, 0.08f, 0.16f)));
        RunUploadFrame(device, () => uploader.Sync(surface));
        byte[] fullPixels = new byte[512 * 512 * 4];
        Action dirtyUploads = () =>
        {
            const int iterations = 12;
            for (int i = 0; i < iterations; i++)
            {
                surface.Invalidate();
                surface.Render(canvas => canvas.FillRect(new DrawingRect(20 + i, 20, 32, 32),
                    DrawingBrush.Solid(new DrawingColor(0.8f, 0.2f, 0.6f))));
                uploader.Sync(surface);
            }
        };
        long start = Stopwatch.GetTimestamp();
        const int iterations = 12;
        RunUploadFrame(device, dirtyUploads);
        double dirtyMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        long dirtyBytes = (long)32 * 32 * 4 * iterations;
        double dirtyBandwidth = dirtyBytes / (dirtyMs / 1000) / (1024 * 1024);
        Print("Dirty-region surface upload", dirtyMs / iterations, 0, dirtyBandwidth,
            $"{dirtyBytes:N0} B uploaded", "MB/s");

        RHITextureHandle fullTexture = device.CreateTexture(new RHITextureDesc(512, 512, RHIFormat.R8G8B8A8_UNorm,
            RHITextureUsage.ShaderResource, DebugName: "DrawingFullUploadBench"));
        try
        {
            start = Stopwatch.GetTimestamp();
            RunUploadFrame(device, () =>
            {
                for (int i = 0; i < iterations; i++)
                {
                    device.UploadTextureRegion2D(fullTexture, fullPixels, 0, 0, 512, 512, 512 * 4);
                }
            });
            double fullMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            long fullBytes = (long)fullPixels.Length * iterations;
            Print("Full-surface upload baseline", fullMs / iterations, 0,
                fullBytes / (fullMs / 1000) / (1024 * 1024), $"{fullBytes:N0} B uploaded", "MB/s");
        }
        finally
        {
            device.WaitIdle();
            device.DestroyTexture(fullTexture);
        }
    }

    private static void RunUploadFrame(IRHIDevice device, Action upload)
    {
        device.BeginFrame();
        bool frameEnded = false;
        try
        {
            upload();
            device.EndFrame();
            frameEnded = true;
        }
        finally
        {
            if (!frameEnded)
            {
                try
                { device.EndFrame(); }
                catch
                {
                    // Preserve the failed upload and still attempt to drain the device.
                }
            }
            device.WaitIdle();
        }
    }

    private static void Measure(string name, int operations, Func<long> workload, string unit)
    {
        _ = workload();
        long before = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        long result = workload();
        double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Print(name, ms, 0, result / (ms / 1000), $"{allocated:N0} B", unit);
    }

    private static void Print(string name, double cpuMs, double gpuMs, double throughput, string allocations,
        string unit = "ops/s")
    {
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"{name,-43} | {cpuMs,8:F3} | {gpuMs,8:F3} | {throughput,12:N1} {unit,-4} | {allocations,10}"));
    }

    private static DrawingPath CreateBezierPath()
    {
        DrawingPathBuilder builder = new();
        for (int i = 0; i < 8; i++)
        {
            float x = 16 + i * 75;
            float y = 25 + i % 2 * 18;
            builder.MoveTo(new Vector2(x, y))
                .CubicTo(new Vector2(x + 24, 330), new Vector2(x + 50, 20), new Vector2(x + 68, 210))
                .CubicTo(new Vector2(x + 85, 370), new Vector2(x + 25, 300), new Vector2(x + 3, 380));
        }
        return builder.Build();
    }

    private static DrawingDisplayList CreateArtwork(DrawingPath path)
    {
        VectorBuiltinFontFace font = new();
        DrawingGlyphRun title = new BasicDrawingTextShaper().Shape("AIBOU DRAWING 2D",
            new DrawingTextStyle(font, 28, DrawingColor.White));
        DrawingPath circle = DrawingPath.CreateCircle(new Vector2(560, 72), 34);
        DrawingDisplayList badge = new DrawingDisplayListBuilder()
            .FillPath(circle, DrawingBrush.RadialGradient(new Vector2(548, 60), 42,
            [
                new DrawingGradientStop(0, new DrawingColor(0.9f, 0.95f, 1f)),
                new DrawingGradientStop(1, new DrawingColor(0.15f, 0.4f, 1f, 0.1f))
            ])).Build();

        return new DrawingDisplayListBuilder()
            .Clear(new DrawingColor(0.02f, 0.035f, 0.08f))
            .FillRect(new DrawingRect(0, 0, Width, Height),
                DrawingBrush.LinearGradient(Vector2.Zero, new Vector2(0, Height),
                [
                    new DrawingGradientStop(0, new DrawingColor(0.08f, 0.16f, 0.34f)),
                    new DrawingGradientStop(1, new DrawingColor(0.02f, 0.025f, 0.075f))
                ]))
            .ClipRect(new DrawingRect(12, 12, Width - 24, Height - 24))
            .PushLayer(new DrawingLayerDesc(0.82f, DrawingBlendMode.Additive))
            .StrokePath(path,
                DrawingBrush.LinearGradient(Vector2.Zero, new Vector2(Width, Height),
                [
                    new DrawingGradientStop(0, new DrawingColor(0.12f, 0.75f, 1f)),
                    new DrawingGradientStop(0.52f, new DrawingColor(0.65f, 0.4f, 1f)),
                    new DrawingGradientStop(1, new DrawingColor(1f, 0.36f, 0.7f))
                ]), new DrawingStrokeStyle(5, DrawingLineCap.Round, DrawingLineJoin.Round))
            .PopLayer()
            .DrawDisplayList(badge)
            .DrawGlyphRun(title, new Vector2(28, 54), DrawingBrush.Solid(DrawingColor.White))
            .Build();
    }

    private static DrawingDisplayList CreateReplayList() =>
        new DrawingDisplayListBuilder()
            .FillRect(new DrawingRect(20, 18, 92, 54),
                DrawingBrush.Solid(new DrawingColor(0.24f, 0.66f, 0.96f)))
            .Build();
}
