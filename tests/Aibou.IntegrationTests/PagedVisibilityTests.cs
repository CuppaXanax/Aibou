using System.Diagnostics;
using System.Numerics;
using Aibou.Content.Assets;
using Aibou.Content.VirtualGeometry;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Rendering;
using Aibou.Rendering.Outdoors;
using Aibou.Rendering.VirtualGeometry;
using Aibou.Rhi;
using Aibou.Rhi.D3D12;
using Aibou.Rhi.Vulkan;
using Xunit;
using Xunit.Abstractions;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
public sealed class PagedVisibilityTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void RiverCutRecoversAfterColdStartAndEviction(string backend)
    {
        (bool available, string detail) = PrismGpuFixture.ProbeBackend(backend);
        if (!available)
        {
            throw Xunit.Sdk.SkipException.ForSkip(detail);
        }
        const uint size = 128;
        var builder = AibouHostBuilder.Create();
        if (backend == "d3d12")
        {
            builder.UseD3D12Rhi(o => { o.InitialWidth = size; o.InitialHeight = size; });
        }
        else
        {
            builder.UseVulkanRhi(o => { o.InitialWidth = size; o.InitialHeight = size; o.EnableValidation = true; });
        }
        var anchor = new WorldOrigin(1_000_000_000, 0, -1_000_000_000);
        var pass = new VirtualizedGeometryPass(size, size) { ErrorThreshold = 0, MeshOrigin = anchor };
        using var host = builder.AddRenderGraph(o => { o.Width = size; o.Height = size; o.EnableTemporalJitter = false; })
            .AddRenderPass(_ => pass).Build();
        host.Start();
        var device = host.Services.GetRequiredService<IRhiDevice>();
        var scene = host.Services.GetRequiredService<RendererSubsystem>().Scene;
        scene.ShiftOrigin(new Vector3(-1_000_000_000, 0, 1_000_000_000));
        scene.Camera = CameraState.CreateDefault(size, size);
        scene.Camera.ProjectionType = CameraProjectionType.Orthographic;
        scene.Camera.OrthographicHeight = 36;
        scene.Camera.Position = new Vector3(16, 30, 16);
        scene.Camera.Target = new Vector3(16, 0, 16);
        scene.Camera.Up = -Vector3.UnitZ;
        var mesh = OutdoorTerrain.CreateTile(anchor.X, anchor.Z, 32, 256,
            static (x, z) => (float)(Math.Cos(x * Math.Tau / 16) + 0.3 * Math.Sin(z)));
        var cook = Stopwatch.StartNew();
        var dag = ClusterDagBuilder.Build(mesh, 6);
        var table = VirtualGeometryPageTable.Build(dag);
        cook.Stop();
        int leaves = table.Pages.Count(p => p.LodLevel == 0);
        int budget = table.RootPageCount + leaves;
        Assert.True(budget < table.Pages.Length);
        pass.Initialize(device, host.Services.GetRequiredService<IShaderCompiler>(), dag, budget);
        var pool = Assert.IsType<VirtualGeometryPagePool>(pass.PagePool);
        pool.MaxLoadsPerFrame = 0;
        var pixels = new byte[size * size * 4];
        int Capture()
        {
            host.RunFrames(1);
            device.WaitIdle();
            Assert.True(device.TryReadbackTexture2D(device.GetBackBufferTexture(), pixels, out _, out _));
            Assert.InRange(pool.ResidentPageCount, table.RootPageCount, budget);
            int covered = 0;
            for (int i = 0; i < pixels.Length; i += 4)
            {
                if (Math.Abs(pixels[i] - 20) > 2 || Math.Abs(pixels[i + 1] - 31) > 2 || Math.Abs(pixels[i + 2] - 51) > 2)
                {
                    covered++;
                }
            }
            Assert.InRange(covered, 12500, 13500);
            return covered;
        }

        int cold = Capture();
        int coarse = pass.SubmittedTriangles;
        Assert.Equal(leaves, pool.PageFaultsLastFrame);
        Assert.Equal(dag.MaxLodLevel, pool.SelectedLod);
        pool.MaxLoadsPerFrame = 1;
        int maxJump = 0;
        double peakColorChange = 0;
        byte[] prior = pixels.ToArray();
        int previous = cold;
        void Recover(int frames)
        {
            for (int i = 0; i < frames; i++)
            {
                int coverage = Capture();
                long delta = 0;
                for (int channel = 0; channel < pixels.Length; channel++)
                {
                    delta += Math.Abs(pixels[channel] - prior[channel]);
                }
                peakColorChange = Math.Max(peakColorChange, delta / (size * size * 3 * 255d));
                pixels.CopyTo(prior, 0);
                maxJump = Math.Max(maxJump, Math.Abs(coverage - previous));
                previous = coverage;
            }
            Assert.Equal(pool.DesiredLod, pool.SelectedLod);
        }
        Recover(leaves);
        Assert.Equal(mesh.Indices.Length / 3, pass.SubmittedTriangles);
        Assert.True(coarse < pass.SubmittedTriangles);
        byte[] reference = pixels.ToArray();
        scene.ShiftOrigin(new Vector3(-16, -4, -16));
        Capture();
        Assert.True(reference.AsSpan().SequenceEqual(pixels));
        pass.ErrorThreshold = dag.Clusters.Where(c => c.LodLevel == 1).Max(c => c.SelfError) * size / 36f * 1.001f;
        Recover(leaves);
        Assert.Equal(1, pool.SelectedLod);
        Assert.True(pool.TotalPagesEvicted > 0);
        pass.ErrorThreshold = 0;
        Recover(leaves);
        Assert.True(reference.AsSpan().SequenceEqual(pixels));
        Assert.Equal(0, pass.UploadedBytesLastFrame);
        const int warmFrames = 16;
        var warm = Stopwatch.StartNew();
        long before = GC.GetAllocatedBytesForCurrentThread();
        host.RunFrames(warmFrames);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        device.WaitIdle();
        warm.Stop();
        output.WriteLine($"{backend}: DAG+pages {cook.Elapsed.TotalMilliseconds:F2} ms, " +
            $"warm synchronized {warm.Elapsed.TotalMilliseconds / warmFrames:F3} ms/frame, " +
            $"{allocated / warmFrames} B/frame calling thread, last geometry upload {pass.UploadedBytesLastFrame} B.");
        Assert.Equal(0, pass.UploadedBytesLastFrame);
        Assert.InRange(maxJump, 0, 128);
        Assert.InRange(peakColorChange, 0, 0.02);

        int fullDetail = pass.SubmittedTriangles;
        long reserved = pass.GeometryBufferBytes;
        Assert.InRange(reserved, 1, (long)budget * VirtualGeometryPageTable.DefaultClustersPerPage *
            ClusterDagBuilder.MaxClusterTriangles * 3 * 32 * 3);
        // Move the camera through the river, not just the origin under a fixed view.
        scene.Camera.OrthographicHeight = 6;
        for (int step = -10; step <= 10; step += 2)
        {
            scene.Camera.Position = new Vector3(step, 26, 0);
            scene.Camera.Target = new Vector3(step, -4, 0);
            host.RunFrames(1);
            device.WaitIdle();
            Assert.True(device.TryReadbackTexture2D(device.GetBackBufferTexture(), pixels, out _, out _));
            Assert.InRange(pass.SubmittedTriangles, 1, fullDetail - 1);
            Assert.Equal(reserved, pass.GeometryBufferBytes);
            int holes = 0;
            for (int i = 0; i < pixels.Length; i += 4)
            {
                if (pixels[i + 1] <= 32)
                {
                    holes++;
                }
            }
            Assert.Equal(0, holes);
        }
        scene.Camera.Position = new Vector3(0, 26, 0);
        scene.Camera.Target = new Vector3(0, -4, 0);
        scene.Camera.OrthographicHeight = 36;
        var texels = new byte[32 * 32 * 4];
        for (int i = 0; i < texels.Length; i += 4)
        {
            texels[i] = (byte)(i % 128 * 2);
            texels[i + 3] = 255;
        }
        pass.TextureCache = new VirtualTextureResidency(new AibouTexture { Width = 32, Height = 32, RgbaPixels = texels }, 3 * 256, 8);
        Matrix4x4 light = Matrix4x4.CreateLookAt(new(38, 32, 28), new(16, 0, 16), Vector3.UnitY)
            * Matrix4x4.CreateOrthographic(48, 48, 1, 80)
            * Matrix4x4.CreateScale(0.5f, -0.5f, 1) * Matrix4x4.CreateTranslation(0.5f, 0.5f, 0);
        pass.ShadowCache = new VirtualShadowCache(dag, light, 64, 16, 3, 16);
        Capture();
        Assert.False(reference.AsSpan().SequenceEqual(pixels));
        Capture();
        Assert.InRange(pass.TextureCache.ResidentBytes, 512, 768);
        Assert.InRange(pass.ShadowCache.ResidentTileCount, 1, 3);
        Assert.True(pass.GeometryBufferBytes > 0);
        output.WriteLine($"{backend}: {budget}/{table.Pages.Length} pages, {pass.GeometryBufferBytes} GPU bytes, " +
            $"{coarse} -> {pass.SubmittedTriangles} triangles in {leaves} frames, {pool.TotalPagesEvicted} evictions, " +
            $"max coverage jump {maxJump}/{cold} pixels, peak RGB change {peakColorChange:P4}.");
        if (device is VulkanRhiDevice vulkan)
        {
            Assert.Equal(0, vulkan.ValidationErrorCount);
        }
        pass.Dispose();
    }
}
