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

public sealed class VirtualizedGeometryE2ETests
{
    [Fact]
    public async Task VirtualizedGeometryPass_SwRasterizesClusterDagIntoVisBufferWithZeroAllocations()
    {
        const uint w = 320, h = 180;
        var profiler = new FrameProfiler(128);
        var vgPass = new VirtualizedGeometryPass(w, h) { ErrorThreshold = 0.0f };

        using var host = AibouHostBuilder.Create()
            .UseD3D12Rhi(o => { o.InitialWidth = w; o.InitialHeight = h; })
            .AddRenderGraph(o => { o.Width = w; o.Height = h; })
            .AddRenderPass(_ => vgPass)
            .UseFrameMiddleware(_ => new FrameProfilerMiddleware(profiler))
            .Build();

        host.Start();
        var rhi = host.Services.GetRequiredService<IRhiDevice>();
        var compiler = host.Services.GetRequiredService<IShaderCompiler>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();

        var importer = new GltfVrmAssetImporter();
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
            if (rgba[i] != 20 || rgba[i + 1] != 31 || rgba[i + 2] != 51) shadedPixels++;
        }
        Assert.True(shadedPixels > 500, $"Expected >500 material-shaded VisBuffer pixels, got {shadedPixels}.");

        vgPass.Dispose();
    }
}
