using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Aibou.Content.Assets;
using Aibou.Content.VirtualGeometry;
using Aibou.Core.Diagnostics;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Rendering;
using Aibou.Rendering.VirtualGeometry;
using Aibou.Rhi;
using Aibou.Rhi.D3D12;

namespace Aibou.Benchmarks;

/// <summary>
/// Benchmarks the virtualized geometry Cluster DAG and compute software Visibility Buffer pass across triangle scaling, distance LOD cuts, and output resolutions on Direct3D 12 hardware.
/// </summary>
public static class VirtualGeometryBenchmarkRunner
{
    /// <summary>Runs the short, fixed-input hardware profile used for tuning and CI smoke checks.</summary>
    [SuppressMessage("Reliability", "CA2000", Justification = "AddRenderPass transfers vgPass ownership to the render graph, which is disposed with the host.")]
    public static void RunCiBudget()
    {
        VirtualGeometryBenchmarkProfile profile = new();
        Console.WriteLine("=== Aibou Virtual Geometry CI Budget ===");
        Console.WriteLine($"Input: grid={profile.GridDivisions}², {profile.Width}x{profile.Height}, " +
                          $"distance={profile.CameraDistance:F1}m, error={profile.ErrorThresholdPixels:F2}px, " +
                          $"pages={profile.MaxResidentPages}, loads/frame={profile.MaxLoadsPerFrame}");

        var mesh = GenerateDisplacedGridMesh("VirtualGeometryCi", profile.GridDivisions, size: 12f);
        var dag = ClusterDagBuilder.Build(mesh, maxLevels: 7);
        var vgPass = new VirtualizedGeometryPass(profile.Width, profile.Height)
        {
            ErrorThreshold = profile.ErrorThresholdPixels
        };

        using var host = AibouHostBuilder.Create()
            .UseD3D12Rhi(o =>
            {
                o.InitialWidth = profile.Width;
                o.InitialHeight = profile.Height;
            })
            .AddRenderGraph(o =>
            {
                o.Width = profile.Width;
                o.Height = profile.Height;
            })
            .AddRenderPass(_ => vgPass)
            .Build();
        host.Start();
        var rhi = host.Services.GetRequiredService<IRhiDevice>();
        var compiler = host.Services.GetRequiredService<IShaderCompiler>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        vgPass.Initialize(rhi, compiler, dag, profile.MaxResidentPages);
        var pagePool = vgPass.PagePool ?? throw new InvalidOperationException("Virtual geometry page pool was not initialized.");
        pagePool.MaxLoadsPerFrame = profile.MaxLoadsPerFrame;
        renderer.Scene.Camera.Position = new Vector3(0, profile.CameraDistance * 0.55f, profile.CameraDistance);
        renderer.Scene.Camera.Target = Vector3.Zero;

        host.RunFrames(profile.WarmupFrames);
        rhi.WaitIdle();
        long before = GC.GetTotalAllocatedBytes(precise: true);
        host.RunFrames(profile.MeasuredFrames);
        rhi.WaitIdle();
        long allocations = GC.GetTotalAllocatedBytes(precise: true) - before;
        int coveredPixels = CountRasterizedPixels(rhi, profile.Width, profile.Height);
        Console.WriteLine($"  DAG clusters={dag.Clusters.Length:N0} | resident pages={pagePool.ResidentPageCount}/{profile.MaxResidentPages} | " +
                          $"allocations={allocations:N0} B | covered pixels={coveredPixels:N0}");

        if (pagePool.ResidentPageCount > profile.MaxResidentPages)
        {
            throw new InvalidOperationException("Virtual geometry resident page budget was exceeded.");
        }

        if (allocations != 0)
        {
            throw new InvalidOperationException($"Virtual geometry steady-state allocated {allocations:N0} B.");
        }

        if (coveredPixels < profile.MinimumCoveredPixels)
        {
            throw new InvalidOperationException($"Virtual geometry covered {coveredPixels:N0} pixels; expected at least {profile.MinimumCoveredPixels:N0}.");
        }
    }

    public static void RunAll()
    {
        Console.WriteLine("=== Aibou Virtualized Geometry Stress Suite (Direct3D 12 Visibility Buffer) ===");
        Console.WriteLine();

        // Suite A: Constant-Cost Scaling (20k -> 100k -> 500k -> 2M source triangles @ 1080p)
        Console.WriteLine("--- Suite A: Triangle Complexity Scaling @ 1920x1080 (0.5px Screen-Space Error Cut vs. LOD0) ---");
        PrintHeader();
        RunScenario("20k tris  | DAG 0.5px| 1080p", gridDivs: 100, width: 1920, height: 1080, camDist: 16f, errorThresholdPx: 0.5f);
        RunScenario("100k tris | DAG 0.5px| 1080p", gridDivs: 224, width: 1920, height: 1080, camDist: 16f, errorThresholdPx: 0.5f);
        RunScenario("500k tris | DAG 0.5px| 1080p", gridDivs: 500, width: 1920, height: 1080, camDist: 16f, errorThresholdPx: 0.5f);
        RunScenario("2.0M tris | DAG 0.5px| 1080p", gridDivs: 1000, width: 1920, height: 1080, camDist: 16f, errorThresholdPx: 0.5f);
        Console.WriteLine(new string('-', 128));
        RunScenario("20k tris  | LOD0 All | 1080p", gridDivs: 100, width: 1920, height: 1080, camDist: 16f, errorThresholdPx: 0.0f);
        RunScenario("500k tris | LOD0 All | 1080p", gridDivs: 500, width: 1920, height: 1080, camDist: 16f, errorThresholdPx: 0.0f);
        RunScenario("2.0M tris | LOD0 All | 1080p", gridDivs: 1000, width: 1920, height: 1080, camDist: 16f, errorThresholdPx: 0.0f);

        Console.WriteLine();

        // Suite B: Distance / Screen-Space Error Cut Sweep (1.0M tris @ 1080p)
        Console.WriteLine("--- Suite B: Distance LOD-Cut Sweep (1.0M Source Tris @ 1920x1080, 0.5px Error Target) ---");
        PrintHeader();
        var oneMillionMesh = GenerateDisplacedGridMesh("Terrain1M", 708, size: 12f);
        var buildSw = Stopwatch.StartNew();
        var oneMillionDag = ClusterDagBuilder.Build(oneMillionMesh, maxLevels: 8);
        buildSw.Stop();
        Console.WriteLine($"  (Built 1.0M-tri Cluster DAG: {oneMillionDag.Clusters.Length:N0} clusters across {oneMillionDag.MaxLodLevel + 1} LODs in {buildSw.Elapsed.TotalMilliseconds:F1} ms)");
        RunPrebuiltScenario("1.0M tris | Dist  6m (Close)", oneMillionDag, 1920, 1080, camDist: 6f, errorThresholdPx: 0.5f, buildSw.Elapsed.TotalMilliseconds);
        RunPrebuiltScenario("1.0M tris | Dist 16m (Mid)  ", oneMillionDag, 1920, 1080, camDist: 16f, errorThresholdPx: 0.5f, buildSw.Elapsed.TotalMilliseconds);
        RunPrebuiltScenario("1.0M tris | Dist 40m (Far)  ", oneMillionDag, 1920, 1080, camDist: 40f, errorThresholdPx: 0.5f, buildSw.Elapsed.TotalMilliseconds);
        RunPrebuiltScenario("1.0M tris | Dist 90m (VFar) ", oneMillionDag, 1920, 1080, camDist: 90f, errorThresholdPx: 0.5f, buildSw.Elapsed.TotalMilliseconds);

        Console.WriteLine();

        // Suite C: Output Resolution Scaling (500k tris @ 720p / 1080p / 4K — proves pixel-error resolution sensitivity)
        Console.WriteLine("--- Suite C: Resolution Scaling (500k Source Tris, 0.5px Error Target @ 8m — Cut Scales With Resolution) ---");
        PrintHeader();
        var halfMillionMesh = GenerateDisplacedGridMesh("Terrain500k", 500, size: 12f);
        buildSw.Restart();
        var halfMillionDag = ClusterDagBuilder.Build(halfMillionMesh, maxLevels: 8);
        buildSw.Stop();
        RunPrebuiltScenario("500k tris | 720p  (1280x720) ", halfMillionDag, 1280, 720, camDist: 8f, errorThresholdPx: 0.5f, buildSw.Elapsed.TotalMilliseconds);
        RunPrebuiltScenario("500k tris | 1080p (1920x1080)", halfMillionDag, 1920, 1080, camDist: 8f, errorThresholdPx: 0.5f, buildSw.Elapsed.TotalMilliseconds);
        RunPrebuiltScenario("500k tris | 4K    (3840x2160)", halfMillionDag, 3840, 2160, camDist: 8f, errorThresholdPx: 0.5f, buildSw.Elapsed.TotalMilliseconds);

        Console.WriteLine();

        // Suite D: Visual Correctness — Full-Res LOD0 Reference vs. Screen-Space DAG Cut
        Console.WriteLine("--- Suite D: Visual Correctness (Full-Res LOD0 Reference vs. 0.5px DAG Cut @ 1920x1080) ---");
        RunVisualFidelityDiff(halfMillionDag, 1920, 1080, camDist: 16f, errorThresholdPx: 0.5f);

        Console.WriteLine();

        // Suite E: Hybrid HW vs. SW Rasterizer Crossover Sweep on Windows ARM64
        Console.WriteLine("--- Suite E: Hybrid HW vs. SW Rasterizer Crossover Sweep (Large 4K Tris vs. Micro 1080p Tris) ---");
        Console.WriteLine($"{"Mode",-32} | {"SW Clus",8} | {"HW Clus",8} | {"CPU avg",8} | {"GPU ms",7} | {"FPS",7} | {"VisPx",9}");
        Console.WriteLine(new string('-', 98));
        RunHybridSweepRow("4K Close (500k, 8m) | Pure HW ", halfMillionDag, 3840, 2160, camDist: 8f, errorPx: 0.5f, hwThreshPx: 0.0f);
        RunHybridSweepRow("4K Close (500k, 8m) | Hyb  4px", halfMillionDag, 3840, 2160, camDist: 8f, errorPx: 0.5f, hwThreshPx: 4.0f);
        RunHybridSweepRow("4K Close (500k, 8m) | Hyb  8px", halfMillionDag, 3840, 2160, camDist: 8f, errorPx: 0.5f, hwThreshPx: 8.0f);
        RunHybridSweepRow("4K Close (500k, 8m) | Hyb 16px", halfMillionDag, 3840, 2160, camDist: 8f, errorPx: 0.5f, hwThreshPx: 16.0f);
        RunHybridSweepRow("4K Close (500k, 8m) | Hyb 32px", halfMillionDag, 3840, 2160, camDist: 8f, errorPx: 0.5f, hwThreshPx: 32.0f);
        RunHybridSweepRow("4K Close (500k, 8m) | Pure SW ", halfMillionDag, 3840, 2160, camDist: 8f, errorPx: 0.5f, hwThreshPx: 1e9f);
        Console.WriteLine(new string('-', 98));
        RunHybridSweepRow("1080p Micro (1M,16m)| Pure HW ", oneMillionDag, 1920, 1080, camDist: 16f, errorPx: 0.0f, hwThreshPx: 0.0f);
        RunHybridSweepRow("1080p Micro (1M,16m)| Hyb  4px", oneMillionDag, 1920, 1080, camDist: 16f, errorPx: 0.0f, hwThreshPx: 4.0f);
        RunHybridSweepRow("1080p Micro (1M,16m)| Hyb  8px", oneMillionDag, 1920, 1080, camDist: 16f, errorPx: 0.0f, hwThreshPx: 8.0f);
        RunHybridSweepRow("1080p Micro (1M,16m)| Hyb 16px", oneMillionDag, 1920, 1080, camDist: 16f, errorPx: 0.0f, hwThreshPx: 16.0f);
        RunHybridSweepRow("1080p Micro (1M,16m)| Pure SW ", oneMillionDag, 1920, 1080, camDist: 16f, errorPx: 0.0f, hwThreshPx: 1e9f);
    }

    private static void RunHybridSweepRow(
        string label,
        VirtualGeometryMesh dag,
        uint width,
        uint height,
        float camDist,
        float errorPx,
        float hwThreshPx)
    {
        var profiler = new FrameProfiler(256);
        var vgPass = new VirtualizedGeometryPass(width, height)
        {
            ErrorThreshold = errorPx,
            HwRasterThresholdPx = hwThreshPx
        };

        using var host = AibouHostBuilder.Create()
            .UseD3D12Rhi(o =>
            {
                o.InitialWidth = width;
                o.InitialHeight = height;
            })
            .AddRenderGraph(o =>
            {
                o.Width = width;
                o.Height = height;
            })
            .AddRenderPass(_ => vgPass)
            .UseFrameMiddleware(_ => new FrameProfilerMiddleware(profiler))
            .Build();

        host.Start();
        var rhi = host.Services.GetRequiredService<IRhiDevice>();
        var compiler = host.Services.GetRequiredService<IShaderCompiler>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();

        vgPass.Initialize(rhi, compiler, dag);
        var camPos = new Vector3(0f, camDist * 0.55f, camDist);
        renderer.Scene.Camera.Position = camPos;
        renderer.Scene.Camera.Target = Vector3.Zero;

        host.RunFrames(15);
        rhi.WaitIdle();

        float projScaleY = MathF.Abs(renderer.Scene.Camera.ProjectionMatrix.M22) * height * 0.5f;
        ComputeHybridSplitStats(dag, camPos, errorPx, projScaleY, hwThreshPx, out int swClus, out int hwClus);

        profiler.Reset();
        host.RunFrames(60);
        rhi.WaitIdle();

        var summary = profiler.ComputeSummary(warmupFramesToSkip: 0);
        double gpuMs = rhi.LastGpuFrameTimeMs;
        double effectiveMs = System.Math.Max(summary.AvgFrameMs, gpuMs);
        double fps = effectiveMs > 0.001 ? 1000.0 / effectiveMs : 0.0;
        int visPixels = CountRasterizedPixels(rhi, width, height);

        Console.WriteLine(
            $"{label,-32} | {swClus,8:N0} | {hwClus,8:N0} | {summary.AvgFrameMs,6:F2}ms | {gpuMs,5:F2}ms | {fps,7:F0} | {visPixels,9:N0}");

        vgPass.Dispose();
    }

    private static void ComputeHybridSplitStats(
        VirtualGeometryMesh dag,
        Vector3 camPos,
        float errorPx,
        float projScaleY,
        float hwThreshPx,
        out int swClusters,
        out int hwClusters)
    {
        swClusters = 0;
        hwClusters = 0;
        var clusters = dag.Clusters;
        for (int i = 0; i < clusters.Length; i++)
        {
            ref readonly var c = ref clusters[i];
            float selfDist = MathF.Max(0.25f, Vector3.Distance(camPos, c.BoundsCenter) - c.BoundsRadius);
            float selfPx = (c.SelfError * projScaleY) / selfDist;
            float parentPx = c.ParentError >= 1e30f
                ? 1e30f
                : (c.ParentError * projScaleY) / MathF.Max(0.25f, Vector3.Distance(camPos, c.ParentBoundsCenter) - c.ParentBoundsRadius);
            if (!(selfPx <= errorPx && parentPx > errorPx))
            {
                continue;
            }

            float projDiamPx = (2.0f * c.BoundsRadius * projScaleY) / selfDist;
            float avgTriEdgePx = projDiamPx / MathF.Max(1.0f, MathF.Sqrt(c.TriangleCount));
            if (hwThreshPx < 1e7f && avgTriEdgePx >= hwThreshPx)
            {
                hwClusters++;
            }
            else
            {
                swClusters++;
            }
        }
    }

    private static void PrintHeader()
    {
        Console.WriteLine($"{"Scenario",-29} | {"DAG Clus",8} | {"Cut Clus",8} | {"Cut Tris",9} | {"CPU avg",8} | {"GPU ms",7} | {"FPS",7} | {"Alloc/60f",9} | {"VisPx",9}");
        Console.WriteLine(new string('-', 128));
    }

    private static void RunScenario(string label, int gridDivs, uint width, uint height, float camDist, float errorThresholdPx)
    {
        var mesh = GenerateDisplacedGridMesh(label, gridDivs, size: 12f);
        var sw = Stopwatch.StartNew();
        var dag = ClusterDagBuilder.Build(mesh, maxLevels: 8);
        sw.Stop();
        RunPrebuiltScenario(label, dag, width, height, camDist, errorThresholdPx, sw.Elapsed.TotalMilliseconds);
    }

    private static void RunPrebuiltScenario(
        string label,
        VirtualGeometryMesh dag,
        uint width,
        uint height,
        float camDist,
        float errorThresholdPx,
        double buildMs)
    {
        var profiler = new FrameProfiler(256);
        var vgPass = new VirtualizedGeometryPass(width, height) { ErrorThreshold = errorThresholdPx };

        using var host = AibouHostBuilder.Create()
            .UseD3D12Rhi(o =>
            {
                o.InitialWidth = width;
                o.InitialHeight = height;
            })
            .AddRenderGraph(o =>
            {
                o.Width = width;
                o.Height = height;
            })
            .AddRenderPass(_ => vgPass)
            .UseFrameMiddleware(_ => new FrameProfilerMiddleware(profiler))
            .Build();

        using var passLifetime = vgPass;
        host.Start();
        var rhi = host.Services.GetRequiredService<IRhiDevice>();
        var compiler = host.Services.GetRequiredService<IShaderCompiler>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();

        vgPass.Initialize(rhi, compiler, dag);

        var camPos = new Vector3(0f, camDist * 0.55f, camDist);
        renderer.Scene.Camera.Position = camPos;
        renderer.Scene.Camera.Target = Vector3.Zero;

        // Warmup first so Camera.ProjectionMatrix is populated before evaluating cut statistics
        host.RunFrames(15);
        rhi.WaitIdle();

        float projScaleY = MathF.Abs(renderer.Scene.Camera.ProjectionMatrix.M22) * height * 0.5f;
        if (projScaleY <= 1f)
        {
            throw new InvalidOperationException($"Invalid camera ProjScaleY={projScaleY}; ProjectionMatrix was not updated.");
        }

        ComputeCutStats(dag, camPos, errorThresholdPx, projScaleY, out int cutClusters, out long cutTris);

        profiler.Reset();
        long allocBefore = GC.GetTotalAllocatedBytes(precise: true);
        host.RunFrames(60);
        long allocAfter = GC.GetTotalAllocatedBytes(precise: true);
        rhi.WaitIdle();

        var summary = profiler.ComputeSummary(warmupFramesToSkip: 0);
        double gpuMs = rhi.LastGpuFrameTimeMs;
        double effectiveMs = System.Math.Max(summary.AvgFrameMs, gpuMs);
        double fps = effectiveMs > 0.001 ? 1000.0 / effectiveMs : 0.0;
        long totalAllocBytes = System.Math.Max(0, allocAfter - allocBefore);

        // Verify GPU VisBuffer output via texture readback
        int visPixels = CountRasterizedPixels(rhi, width, height);

        Console.WriteLine(
            $"{label,-29} | {dag.Clusters.Length,8:N0} | {cutClusters,8:N0} | {cutTris,9:N0} | " +
            $"{summary.AvgFrameMs,6:F2}ms | {gpuMs,5:F2}ms | {fps,7:F0} | {totalAllocBytes,7:N0} B | {visPixels,9:N0}");
    }

    private static void RunVisualFidelityDiff(VirtualGeometryMesh dag, uint width, uint height, float camDist, float errorThresholdPx)
    {
        byte[] refRgba = RenderFrameRgba(dag, width, height, camDist, errorThresholdPx: 0.0f);
        byte[] dagRgba = RenderFrameRgba(dag, width, height, camDist, errorThresholdPx: errorThresholdPx);

        int refCovered = 0, dagCovered = 0, intersection = 0, union = 0, missingFromDag = 0;
        double sumSqErr = 0.0;

        for (int i = 0; i < refRgba.Length; i += 4)
        {
            bool rCov = refRgba[i] != 20 || refRgba[i + 1] != 31 || refRgba[i + 2] != 51;
            bool dCov = dagRgba[i] != 20 || dagRgba[i + 1] != 31 || dagRgba[i + 2] != 51;
            if (rCov)
            {
                refCovered++;
            }

            if (dCov)
            {
                dagCovered++;
            }

            if (rCov && dCov)
            {
                intersection++;
                double dr = refRgba[i] - dagRgba[i];
                double dg = refRgba[i + 1] - dagRgba[i + 1];
                double db = refRgba[i + 2] - dagRgba[i + 2];
                sumSqErr += (dr * dr + dg * dg + db * db) / 3.0;
            }
            if (rCov || dCov)
            {
                union++;
            }

            if (rCov && !dCov)
            {
                missingFromDag++;
            }
        }

        double iouPct = union > 0 ? (100.0 * intersection / union) : 0.0;
        double crackPct = refCovered > 0 ? (100.0 * missingFromDag / refCovered) : 0.0;
        double rgbRmse = intersection > 0 ? Math.Sqrt(sumSqErr / intersection) : 0.0;

        Console.WriteLine($"  LOD0 Ref Pixels: {refCovered:N0} | DAG Cut Pixels: {dagCovered:N0}");
        Console.WriteLine($"  Silhouette IoU : {iouPct:F2}% | Missing/Crack Pixels: {missingFromDag:N0} ({crackPct:F2}%) | Shaded RGB RMSE: {rgbRmse:F2} / 255");
    }

    private static byte[] RenderFrameRgba(VirtualGeometryMesh dag, uint width, uint height, float camDist, float errorThresholdPx)
    {
        var vgPass = new VirtualizedGeometryPass(width, height) { ErrorThreshold = errorThresholdPx };
        using var host = AibouHostBuilder.Create()
            .UseD3D12Rhi(o =>
            {
                o.InitialWidth = width;
                o.InitialHeight = height;
            })
            .AddRenderGraph(o =>
            {
                o.Width = width;
                o.Height = height;
            })
            .AddRenderPass(_ => vgPass)
            .Build();

        host.Start();
        var rhi = host.Services.GetRequiredService<IRhiDevice>();
        var compiler = host.Services.GetRequiredService<IShaderCompiler>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();

        vgPass.Initialize(rhi, compiler, dag);
        renderer.Scene.Camera.Position = new Vector3(0f, camDist * 0.55f, camDist);
        renderer.Scene.Camera.Target = Vector3.Zero;

        host.RunFrames(4);
        rhi.WaitIdle();

        byte[] rgba = new byte[width * height * 4];
        rhi.TryReadbackTexture2D(rhi.GetBackBufferTexture(), rgba, out _, out _);
        vgPass.Dispose();
        return rgba;
    }

    private static void ComputeCutStats(VirtualGeometryMesh dag, Vector3 camPos, float errorThresholdPx, float projScaleY, out int cutClusters, out long cutTris)
    {
        cutClusters = 0;
        cutTris = 0;
        var clusters = dag.Clusters;
        for (int i = 0; i < clusters.Length; i++)
        {
            ref readonly var c = ref clusters[i];
            float selfDist = MathF.Max(0.25f, Vector3.Distance(camPos, c.BoundsCenter) - c.BoundsRadius);
            float selfPx = (c.SelfError * projScaleY) / selfDist;
            float parentPx;
            if (c.ParentError >= 1e30f)
            {
                parentPx = 1e30f;
            }
            else
            {
                float parentDist = MathF.Max(0.25f, Vector3.Distance(camPos, c.ParentBoundsCenter) - c.ParentBoundsRadius);
                parentPx = (c.ParentError * projScaleY) / parentDist;
            }
            if (selfPx <= errorThresholdPx && parentPx > errorThresholdPx)
            {
                cutClusters++;
                cutTris += c.TriangleCount;
            }
        }
    }

    private static int CountRasterizedPixels(IRhiDevice rhi, uint width, uint height)
    {
        byte[] rgba = new byte[width * height * 4];
        if (!rhi.TryReadbackTexture2D(rhi.GetBackBufferTexture(), rgba, out _, out _))
        {
            return -1;
        }

        int count = 0;
        for (int i = 0; i < rgba.Length; i += 4)
        {
            if (rgba[i] != 20 || rgba[i + 1] != 31 || rgba[i + 2] != 51)
            {
                count++;
            }
        }
        return count;
    }

    internal static AibouMesh GenerateDisplacedGridMesh(string name, int divs, float size)
    {
        int vertsPerSide = divs + 1;
        var vertices = new AibouVertex[vertsPerSide * vertsPerSide];
        var indices = new uint[divs * divs * 6];
        var bounds = BoundingBox.Empty;

        float half = size * 0.5f;
        float step = size / divs;

        for (int z = 0; z < vertsPerSide; z++)
        {
            float wz = -half + z * step;
            for (int x = 0; x < vertsPerSide; x++)
            {
                float wx = -half + x * step;
                float wy = MathF.Sin(wx * 0.9f) * MathF.Cos(wz * 0.9f) * 0.85f
                         + MathF.Sin((wx + wz) * 2.1f) * 0.22f;
                float dydx = 0.9f * MathF.Cos(wx * 0.9f) * MathF.Cos(wz * 0.9f) * 0.85f
                           + 2.1f * MathF.Cos((wx + wz) * 2.1f) * 0.22f;
                float dydz = -0.9f * MathF.Sin(wx * 0.9f) * MathF.Sin(wz * 0.9f) * 0.85f
                           + 2.1f * MathF.Cos((wx + wz) * 2.1f) * 0.22f;
                var normal = Vector3.Normalize(new Vector3(-dydx, 1f, -dydz));
                var pos = new Vector3(wx, wy, wz);
                bounds.Encapsulate(pos);
                vertices[z * vertsPerSide + x] = new AibouVertex
                {
                    Position = pos,
                    Normal = normal,
                    TexCoord = new Vector2((float)x / divs, (float)z / divs)
                };
            }
        }

        int idx = 0;
        for (int z = 0; z < divs; z++)
        {
            for (int x = 0; x < divs; x++)
            {
                uint v00 = (uint)(z * vertsPerSide + x);
                uint v10 = v00 + 1;
                uint v01 = (uint)((z + 1) * vertsPerSide + x);
                uint v11 = v01 + 1;

                indices[idx++] = v00;
                indices[idx++] = v01;
                indices[idx++] = v10;

                indices[idx++] = v10;
                indices[idx++] = v01;
                indices[idx++] = v11;
            }
        }

        return new AibouMesh
        {
            Name = name,
            Vertices = vertices,
            Indices = indices,
            Bounds = bounds
        };
    }
}
