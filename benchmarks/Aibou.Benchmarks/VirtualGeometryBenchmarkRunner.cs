using System.Diagnostics;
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
    public static void RunAll()
    {
        Console.WriteLine("=== Aibou Virtualized Geometry Stress Suite (Direct3D 12 Visibility Buffer) ===");
        Console.WriteLine();

        // Suite A: Constant-Cost Scaling (20k -> 100k -> 500k -> 2M source triangles @ 1080p)
        Console.WriteLine("--- Suite A: Triangle Complexity Scaling @ 1920x1080 (DAG Cut vs. Forced LOD0) ---");
        PrintHeader();
        RunScenario("20k tris  | DAG Cut  | 1080p", gridDivs: 100, width: 1920, height: 1080, camDist: 16f, errorThreshold: 0.25f);
        RunScenario("100k tris | DAG Cut  | 1080p", gridDivs: 224, width: 1920, height: 1080, camDist: 16f, errorThreshold: 0.25f);
        RunScenario("500k tris | DAG Cut  | 1080p", gridDivs: 500, width: 1920, height: 1080, camDist: 16f, errorThreshold: 0.25f);
        RunScenario("2.0M tris | DAG Cut  | 1080p", gridDivs: 1000, width: 1920, height: 1080, camDist: 16f, errorThreshold: 0.25f);
        Console.WriteLine(new string('-', 128));
        RunScenario("20k tris  | LOD0 All | 1080p", gridDivs: 100, width: 1920, height: 1080, camDist: 16f, errorThreshold: 0.0f);
        RunScenario("500k tris | LOD0 All | 1080p", gridDivs: 500, width: 1920, height: 1080, camDist: 16f, errorThreshold: 0.0f);
        RunScenario("2.0M tris | LOD0 All | 1080p", gridDivs: 1000, width: 1920, height: 1080, camDist: 16f, errorThreshold: 0.0f);

        Console.WriteLine();

        // Suite B: Distance / Screen-Space Error Cut Sweep (1.0M tris @ 1080p)
        Console.WriteLine("--- Suite B: Distance LOD-Cut Sweep (1.0M Source Tris @ 1920x1080) ---");
        PrintHeader();
        var oneMillionMesh = GenerateDisplacedGridMesh("Terrain1M", 708, size: 12f);
        var buildSw = Stopwatch.StartNew();
        var oneMillionDag = ClusterDagBuilder.Build(oneMillionMesh, maxLevels: 8);
        buildSw.Stop();
        Console.WriteLine($"  (Built 1.0M-tri Cluster DAG: {oneMillionDag.Clusters.Length:N0} clusters across {oneMillionDag.MaxLodLevel + 1} LODs in {buildSw.Elapsed.TotalMilliseconds:F1} ms)");
        RunPrebuiltScenario("1.0M tris | Dist  6m (Close)", oneMillionDag, 1920, 1080, camDist: 6f, errorThreshold: 0.25f, buildSw.Elapsed.TotalMilliseconds);
        RunPrebuiltScenario("1.0M tris | Dist 16m (Mid)  ", oneMillionDag, 1920, 1080, camDist: 16f, errorThreshold: 0.25f, buildSw.Elapsed.TotalMilliseconds);
        RunPrebuiltScenario("1.0M tris | Dist 40m (Far)  ", oneMillionDag, 1920, 1080, camDist: 40f, errorThreshold: 0.25f, buildSw.Elapsed.TotalMilliseconds);
        RunPrebuiltScenario("1.0M tris | Dist 90m (VFar) ", oneMillionDag, 1920, 1080, camDist: 90f, errorThreshold: 0.25f, buildSw.Elapsed.TotalMilliseconds);

        Console.WriteLine();

        // Suite C: Output Resolution Scaling (500k tris @ 720p / 1080p / 4K)
        Console.WriteLine("--- Suite C: Resolution Scaling (500k Source Tris, DAG Cut) ---");
        PrintHeader();
        var halfMillionMesh = GenerateDisplacedGridMesh("Terrain500k", 500, size: 12f);
        buildSw.Restart();
        var halfMillionDag = ClusterDagBuilder.Build(halfMillionMesh, maxLevels: 8);
        buildSw.Stop();
        RunPrebuiltScenario("500k tris | 720p  (1280x720) ", halfMillionDag, 1280, 720, camDist: 16f, errorThreshold: 0.25f, buildSw.Elapsed.TotalMilliseconds);
        RunPrebuiltScenario("500k tris | 1080p (1920x1080)", halfMillionDag, 1920, 1080, camDist: 16f, errorThreshold: 0.25f, buildSw.Elapsed.TotalMilliseconds);
        RunPrebuiltScenario("500k tris | 4K    (3840x2160)", halfMillionDag, 3840, 2160, camDist: 16f, errorThreshold: 0.25f, buildSw.Elapsed.TotalMilliseconds);
    }

    private static void PrintHeader()
    {
        Console.WriteLine($"{"Scenario",-29} | {"DAG Clus",8} | {"Cut Clus",8} | {"Cut Tris",9} | {"CPU avg",8} | {"GPU ms",7} | {"FPS",7} | {"Alloc/60f",9} | {"VisPx",9}");
        Console.WriteLine(new string('-', 128));
    }

    private static void RunScenario(string label, int gridDivs, uint width, uint height, float camDist, float errorThreshold)
    {
        var mesh = GenerateDisplacedGridMesh(label, gridDivs, size: 12f);
        var sw = Stopwatch.StartNew();
        var dag = ClusterDagBuilder.Build(mesh, maxLevels: 8);
        sw.Stop();
        RunPrebuiltScenario(label, dag, width, height, camDist, errorThreshold, sw.Elapsed.TotalMilliseconds);
    }

    private static void RunPrebuiltScenario(
        string label,
        VirtualGeometryMesh dag,
        uint width,
        uint height,
        float camDist,
        float errorThreshold,
        double buildMs)
    {
        var profiler = new FrameProfiler(256);
        var vgPass = new VirtualizedGeometryPass(width, height) { ErrorThreshold = errorThreshold };

        using var host = AibouHostBuilder.Create()
            .UseD3D12Rhi(o => { o.InitialWidth = width; o.InitialHeight = height; })
            .AddRenderGraph(o => { o.Width = width; o.Height = height; })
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

        // Compute exact cut statistics using the same error formula as DagSwRasterCS
        ComputeCutStats(dag, camPos, errorThreshold, out int cutClusters, out long cutTris);

        // Warmup
        host.RunFrames(15);
        rhi.WaitIdle();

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

        vgPass.Dispose();
    }

    private static void ComputeCutStats(VirtualGeometryMesh dag, Vector3 camPos, float errorThreshold, out int cutClusters, out long cutTris)
    {
        cutClusters = 0;
        cutTris = 0;
        var clusters = dag.Clusters;
        for (int i = 0; i < clusters.Length; i++)
        {
            ref readonly var c = ref clusters[i];
            float dist = MathF.Max(0.5f, Vector3.Distance(camPos, c.BoundsCenter) - c.BoundsRadius);
            float projectedError = errorThreshold * dist * 0.15f;
            if (c.SelfError <= projectedError && c.ParentError > projectedError)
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
            return -1;

        int count = 0;
        for (int i = 0; i < rgba.Length; i += 4)
        {
            if (rgba[i] > 60 || rgba[i + 1] > 60)
                count++;
        }
        return count;
    }

    private static AibouMesh GenerateDisplacedGridMesh(string name, int divs, float size)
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
                var pos = new Vector3(wx, wy, wz);
                bounds.Encapsulate(pos);
                vertices[z * vertsPerSide + x] = new AibouVertex
                {
                    Position = pos,
                    Normal = Vector3.UnitY,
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
