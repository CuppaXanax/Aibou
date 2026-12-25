using System.Numerics;
using Aibou.Content.Importers;
using Aibou.Content.VirtualGeometry;
using Aibou.Core.Diagnostics;
using Aibou.Core.Hosting;
using Aibou.Rendering;
using Aibou.Rendering.VirtualGeometry;
using Aibou.Rhi;
using Aibou.Rhi.D3D12;
using Xunit;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
public sealed class VirtualizedGeometryE2ETests
{
    [Fact]
    public void UnpagedResolveUsesVertexColorDefaultColorAndMaterialTint()
    {
        const uint width = 320, height = 180;
        var mesh = new VirtualGeometryMesh
        {
            Vertices =
            [
                Vertex(new(-0.95f, -0.35f, 0), new(1, 0, 0, 1)),
                Vertex(new(-0.45f, -0.35f, 0), new(1, 0, 0, 1)),
                Vertex(new(-0.70f, 0.35f, 0), new(1, 0, 0, 1)),
                Vertex(new(-0.25f, -0.35f, 0), new(0, 0, 1, 1)),
                Vertex(new(0.25f, -0.35f, 0), new(0, 0, 1, 1)),
                Vertex(new(0, 0.35f, 0), new(0, 0, 1, 1)),
                Vertex(new(0.45f, -0.35f, 0), Vector4.Zero),
                Vertex(new(0.95f, -0.35f, 0), Vector4.Zero),
                Vertex(new(0.70f, 0.35f, 0), Vector4.Zero)
            ],
            Indices = [0, 1, 2, 3, 4, 5, 6, 7, 8],
            Clusters =
            [
                new VirtualClusterNode
                {
                    BoundsCenter = Vector3.Zero,
                    BoundsRadius = 1.25f,
                    ParentBoundsCenter = Vector3.Zero,
                    ParentBoundsRadius = 1.25f,
                    TriangleCount = 3,
                    ParentError = float.MaxValue
                }
            ],
            MaxLodLevel = 0
        };
        var pass = new VirtualizedGeometryPass(width, height)
        {
            BaseColor = new Vector4(0.65f, 0.75f, 0.85f, 1f)
        };
        using var host = AibouHostBuilder.Create()
            .UseD3D12Rhi(o => { o.InitialWidth = width; o.InitialHeight = height; })
            .AddRenderGraph(o => { o.Width = width; o.Height = height; })
            .AddRenderPass(_ => pass)
            .Build();

        host.Start();
        var rhi = host.Services.GetRequiredService<IRhiDevice>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        pass.Initialize(rhi, host.Services.GetRequiredService<IShaderCompiler>(), mesh);
        renderer.Scene.Camera.Position = new Vector3(0, 0, 3);
        renderer.Scene.Camera.Target = Vector3.Zero;
        host.RunFrames(2);
        rhi.WaitIdle();

        byte[] rgba = new byte[width * height * 4];
        Assert.True(rhi.TryReadbackTexture2D(rhi.GetBackBufferTexture(), rgba, out _, out _));
        int redPixels = 0, bluePixels = 0, tintedWhitePixels = 0;
        for (int i = 0; i < rgba.Length; i += 4)
        {
            int r = rgba[i], g = rgba[i + 1], b = rgba[i + 2];
            if (r == 20 && g == 31 && b == 51)
            {
                continue;
            }
            if (r > g * 1.5 && r > b * 1.5)
            {
                redPixels++;
            }
            if (b > r * 1.5 && b > g * 1.5)
            {
                bluePixels++;
            }
            if (r > 25 && g > 25 && b > 25 && Math.Abs(r - g) < 40 && Math.Abs(g - b) < 40)
            {
                tintedWhitePixels++;
            }
        }
        Assert.True(redPixels > 10, $"Expected red source vertex color, found {redPixels} red-dominant pixels.");
        Assert.True(bluePixels > 10, $"Expected blue source vertex color, found {bluePixels} blue-dominant pixels.");
        Assert.True(tintedWhitePixels > 10,
            $"Zero/no-color vertices must resolve as white times material tint, found {tintedWhitePixels} tinted-white pixels.");

        byte[] tintedFrame = rgba.ToArray();
        pass.BaseColor = new Vector4(0.2f, 0.9f, 0.3f, 1f);
        host.RunFrames(1);
        rhi.WaitIdle();
        Assert.True(rhi.TryReadbackTexture2D(rhi.GetBackBufferTexture(), rgba, out _, out _));
        Assert.False(tintedFrame.AsSpan().SequenceEqual(rgba),
            "Changing material base color must refresh the unpaged GPU vertex-color buffer.");

        pass.Dispose();
    }

    [Fact]
    public async Task VirtualizedGeometryPass_SwRasterizesClusterDagIntoVisBufferWithZeroAllocations()
    {
        const uint w = 320, h = 180;
        var profiler = new FrameProfiler(128);
        var vgPass = new VirtualizedGeometryPass(w, h) { ErrorThreshold = 0.0f };

        using var host = AibouHostBuilder.Create()
            .UseD3D12Rhi(o =>
            {
                o.InitialWidth = w;
                o.InitialHeight = h;
            })
            .AddRenderGraph(o =>
            {
                o.Width = w;
                o.Height = h;
            })
            .AddRenderPass(_ => vgPass)
            .UseFrameMiddleware(_ => new FrameProfilerMiddleware(profiler))
            .Build();

        host.Start();
        var rhi = host.Services.GetRequiredService<IRhiDevice>();
        var compiler = host.Services.GetRequiredService<IShaderCompiler>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();

        var importer = new GltfAssetImporter();
        using var ms = new MemoryStream(SampleAssetGenerator.GeneratePbrGltf2Glb());
        var pkg = await importer.ImportModelAsync("sphere.glb", ms);
        var dag = ClusterDagBuilder.Build(pkg.Meshes[0], maxLevels: 4);

        vgPass.Initialize(rhi, compiler, dag);
        renderer.Scene.Camera.Position = new Vector3(0f, 0.3f, 2.8f);
        renderer.Scene.Camera.Target = Vector3.Zero;

        // Warmup + measure steady-state 0 B allocations
        host.RunFrames(20);
        profiler.Reset();
        host.RunFrames(30);

        var summary = profiler.ComputeSummary(warmupFramesToSkip: 0);
        Assert.Equal(0, summary.TotalManagedAllocatedBytes);

        // Read back resolved VisBuffer pixels and verify cluster-shaded pixels were rasterized!
        byte[] rgba = new byte[w * h * 4];
        Assert.True(rhi.TryReadbackTexture2D(rhi.GetBackBufferTexture(), rgba, out uint rw, out uint rh));
        Assert.Equal(w, rw);
        Assert.Equal(h, rh);

        // Background is dark navy (20, 31, 51); material-shaded pixels differ from background
        int shadedPixels = 0;
        for (int i = 0; i < rgba.Length; i += 4)
        {
            if (rgba[i] != 20 || rgba[i + 1] != 31 || rgba[i + 2] != 51)
            {
                shadedPixels++;
            }
        }
        Assert.True(shadedPixels > 500, $"Expected >500 material-shaded VisBuffer pixels, got {shadedPixels}.");

        vgPass.Dispose();
    }

    [Fact]
    public async Task VirtualizedGeometryPass_PageStreamingEnforcesStrictBudgetWithWatertightFallback()
    {
        const uint w = 320, h = 180;
        var profiler = new FrameProfiler(128);
        var vgPass = new VirtualizedGeometryPass(w, h) { ErrorThreshold = 0.5f };

        using var host = AibouHostBuilder.Create()
            .UseD3D12Rhi(o =>
            {
                o.InitialWidth = w;
                o.InitialHeight = h;
            })
            .AddRenderGraph(o =>
            {
                o.Width = w;
                o.Height = h;
            })
            .AddRenderPass(_ => vgPass)
            .UseFrameMiddleware(_ => new FrameProfilerMiddleware(profiler))
            .Build();

        host.Start();
        var rhi = host.Services.GetRequiredService<IRhiDevice>();
        var compiler = host.Services.GetRequiredService<IShaderCompiler>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();

        var importer = new GltfAssetImporter();
        using var ms = new MemoryStream(SampleAssetGenerator.GeneratePbrGltf2Glb());
        var pkg = await importer.ImportModelAsync("sphere.glb", ms);
        var dag = ClusterDagBuilder.Build(pkg.Meshes[0], maxLevels: 5);

        // Enforce a strict page budget smaller than total pages
        int budgetPages = Math.Max(2, dag.Clusters.Length / 128);
        vgPass.Initialize(rhi, compiler, dag, maxResidentPages: budgetPages);
        Assert.NotNull(vgPass.PagePool);
        vgPass.PagePool!.MaxLoadsPerFrame = 2;

        renderer.Scene.Camera.Position = new Vector3(0f, 0.3f, 2.8f);
        renderer.Scene.Camera.Target = Vector3.Zero;

        // Frame 1 cold cache: must still render watertight via pinned root pages
        host.RunFrames(1);
        rhi.WaitIdle();
        byte[] frame1 = new byte[w * h * 4];
        Assert.True(rhi.TryReadbackTexture2D(rhi.GetBackBufferTexture(), frame1, out _, out _));
        int coldPixels = CountCoveredPixels(frame1);
        Assert.True(coldPixels > 400, $"Expected watertight coarse fallback on cold frame 1, got {coldPixels} px.");
        Assert.True(vgPass.PagePool.ResidentPageCount <= vgPass.PagePool.MaxResidentPages);

        // Stream over 20 frames across moving camera & verify 0 B steady-state allocations
        host.RunFrames(15);
        profiler.Reset();
        for (int f = 0; f < 20; f++)
        {
            float angle = f * 0.12f;
            renderer.Scene.Camera.Position = new Vector3(MathF.Sin(angle) * 2.8f, 0.35f, MathF.Cos(angle) * 2.8f);
            host.RunFrames(1);
            Assert.True(vgPass.PagePool.ResidentPageCount <= vgPass.PagePool.MaxResidentPages);
        }

        var summary = profiler.ComputeSummary(warmupFramesToSkip: 0);
        Assert.Equal(0, summary.TotalManagedAllocatedBytes);
        vgPass.Dispose();
    }

    [Fact]
    public async Task VirtualizedGeometryPass_TemporalOrbitSweepPreservesSilhouetteAndContinuity()
    {
        const uint w = 320, h = 180;
        var vgPass = new VirtualizedGeometryPass(w, h) { ErrorThreshold = 1.0f, HwRasterThresholdPx = 8.0f };

        using var host = AibouHostBuilder.Create()
            .UseD3D12Rhi(o =>
            {
                o.InitialWidth = w;
                o.InitialHeight = h;
            })
            .AddRenderGraph(o =>
            {
                o.Width = w;
                o.Height = h;
            })
            .AddRenderPass(_ => vgPass)
            .Build();

        host.Start();
        var rhi = host.Services.GetRequiredService<IRhiDevice>();
        var compiler = host.Services.GetRequiredService<IShaderCompiler>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();

        // Test against real Seed-san.vrm if present, otherwise procedural glTF sphere
        string? vrmPath = TryFindRepoAsset("Seed-san.vrm");
        Aibou.Content.Assets.AibouMesh sourceMesh;
        if (vrmPath is not null)
        {
            var importer = new VrmAssetImporter();
            await using var fs = File.OpenRead(vrmPath);
            var pkg = await importer.ImportModelAsync(vrmPath, fs);
            // This orbit tests a static bind-pose snapshot, not animated DAG simplification.
            var original = pkg.Meshes.OrderByDescending(m => m.Indices.Length).First();
            sourceMesh = new Aibou.Content.Assets.AibouMesh
            {
                Vertices = original.Vertices.ToArray(), Indices = original.Indices,
                Lods = original.Lods, Bounds = original.Bounds
            };
            foreach (ref var vertex in sourceMesh.Vertices.AsSpan())
            {
                vertex.BoneWeights = Vector4.Zero;
                vertex.BoneIndex0 = vertex.BoneIndex1 = vertex.BoneIndex2 = vertex.BoneIndex3 = 0;
            }
        }
        else
        {
            var importer = new GltfAssetImporter();
            using var ms = new MemoryStream(SampleAssetGenerator.GeneratePbrGltf2Glb());
            sourceMesh = (await importer.ImportModelAsync("sphere.glb", ms)).Meshes[0];
        }

        var dag = ClusterDagBuilder.Build(sourceMesh, maxLevels: 5);
        vgPass.Initialize(rhi, compiler, dag, maxResidentPages: 32);

        Vector3 center = sourceMesh.Bounds.Center;
        float radius = MathF.Max(0.5f, sourceMesh.Bounds.Extents.Length());
        renderer.Scene.Camera.Target = center;

        byte[] prevFrame = new byte[w * h * 4];
        byte[] currFrame = new byte[w * h * 4];
        int prevCovered = 0;

        // Continuous 16-frame orbit + zoom sweep verifying zero dropouts and smooth temporal continuity
        for (int f = 0; f < 16; f++)
        {
            float angle = f * 0.08f;
            float dist = radius * (2.6f - f * 0.03f);
            renderer.Scene.Camera.Position = center + new Vector3(MathF.Sin(angle) * dist, radius * 0.25f, MathF.Cos(angle) * dist);
            host.RunFrames(1);
            rhi.WaitIdle();

            Assert.True(rhi.TryReadbackTexture2D(rhi.GetBackBufferTexture(), currFrame, out _, out _));
            int covered = CountCoveredPixels(currFrame);
            Assert.True(covered > 200, $"Temporal frame {f} dropped silhouette: only {covered} covered pixels.");

            if (f > 0)
            {
                double coverageRatio = (double)Math.Min(covered, prevCovered) / Math.Max(1, Math.Max(covered, prevCovered));
                Assert.True(coverageRatio > 0.80, $"Temporal silhouette jump on frame {f}: prev={prevCovered}, curr={covered}.");
            }

            Buffer.BlockCopy(currFrame, 0, prevFrame, 0, currFrame.Length);
            prevCovered = covered;
        }

        vgPass.Dispose();
    }

    private static int CountCoveredPixels(byte[] rgba)
    {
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

    private static Aibou.Content.Assets.AibouVertex Vertex(Vector3 position, Vector4 color) => new()
    {
        Position = position,
        Normal = Vector3.UnitZ,
        Color = color
    };


    private static string? TryFindRepoAsset(string fileName)
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, "assets", fileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }
        return null;
    }
}
