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
    public void MixedClusterCutUsesSelectedClustersForDynamicTextureAndShadow(string backend)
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
        var pass = new VirtualizedGeometryPass(size, size) { ErrorThreshold = 1f };
        using var host = builder.AddRenderGraph(o => { o.Width = size; o.Height = size; o.EnableTemporalJitter = false; })
            .AddRenderPass(_ => pass).Build();
        host.Start();
        var device = host.Services.GetRequiredService<IRhiDevice>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var scene = renderer.Scene;
        scene.Camera = CameraState.CreateDefault(size, size);
        scene.Camera.ProjectionType = CameraProjectionType.Orthographic;
        scene.Camera.OrthographicHeight = 2.4f;
        scene.Camera.Position = new Vector3(0, 0, 3);
        scene.Camera.Target = Vector3.Zero;
        var mesh = CreateMixedClusterMesh();
        pass.Initialize(device, host.Services.GetRequiredService<IShaderCompiler>(), mesh, maxResidentPages: 3);
        var pool = Assert.IsType<VirtualGeometryPagePool>(pass.PagePool);
        pool.MaxLoadsPerFrame = 1;

        var texels = new byte[32 * 32 * 4];
        for (int i = 0; i < texels.Length; i += 4)
        {
            texels[i + 1] = 255;
            texels[i + 3] = 255;
        }
        var textureCache = new VirtualTextureResidency(
            new AibouTexture { Width = 32, Height = 32, RgbaPixels = texels }, 3 * 256, tileSize: 8);
        pass.TextureCache = textureCache;
        var worldToShadow = Matrix4x4.CreateScale(0.5f, -0.5f, 0.5f) *
            Matrix4x4.CreateTranslation(0.5f, 0.5f, 0.5f);
        var shadowCache = new VirtualShadowCache(mesh, worldToShadow, 32, 8, 2, 8);
        pass.ShadowCache = shadowCache;

        host.RunFrames(1);
        device.WaitIdle();
        Assert.Equal(0, pool.DesiredLod);
        Assert.Equal(0, pool.SelectedLod);
        Assert.Equal(33, pass.SubmittedTriangles);
        Assert.Equal(2, textureCache.PendingTileCount);
        Assert.InRange(shadowCache.PendingRequestCount, 1, 2);

        byte[] pixels = new byte[size * size * 4];
        Assert.True(device.TryReadbackTexture2D(device.GetBackBufferTexture(), pixels, out _, out _));
        Vector3 left = ReadPixel(pixels, size, 37, 70);
        Vector3 right = ReadPixel(pixels, size, 90, 70);
        Assert.True(left.Y > left.X * 1.5f && left.Y > left.Z * 1.5f,
            $"Selected fine clusters must sample mip 0 texture color; got {left}.");
        Assert.True(right.Y > right.X * 1.5f && right.Y > right.Z * 1.5f,
            $"Selected coarse fallback must sample its own LOD texture mip; got {right}.");
        Assert.True(right.Y > left.Y + 15f,
            $"Coarse root shadow should attenuate the selected fine children; left={left}, right={right}.");
        if (device is VulkanRhiDevice vulkan)
        {
            Assert.Equal(0, vulkan.ValidationErrorCount);
        }
        pass.Dispose();
    }

    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void WarmedCameraReversesSpatialDetailBetweenNearAndFarGroups(string backend)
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
        var pass = new VirtualizedGeometryPass(size, size) { ErrorThreshold = 25f };
        using var host = builder.AddRenderGraph(o => { o.Width = size; o.Height = size; o.EnableTemporalJitter = false; })
            .AddRenderPass(_ => pass).Build();
        host.Start();
        var device = host.Services.GetRequiredService<IRhiDevice>();
        var scene = host.Services.GetRequiredService<RendererSubsystem>().Scene;
        scene.Camera = CameraState.CreateDefault(size, size);
        scene.Camera.ProjectionType = CameraProjectionType.Perspective;
        scene.Camera.Position = new Vector3(0, 0, 3);
        scene.Camera.Target = new Vector3(0, 0, -1);
        pass.Initialize(device, host.Services.GetRequiredService<IShaderCompiler>(),
            CreateNearFarClusterMesh(), maxResidentPages: 3);
        var pool = Assert.IsType<VirtualGeometryPagePool>(pass.PagePool);
        pool.MaxLoadsPerFrame = 1;

        void RenderFrame()
        {
            host.RunFrames(1);
            device.WaitIdle();
        }

        for (int frame = 0; frame < 5; frame++)
        {
            RenderFrame();
        }
        Assert.Equal(3, pass.SubmittedTriangles);
        Assert.Equal(2, pool.ResidentPageCount);
        Assert.Equal(0, pool.PageFaultsLastFrame);
        for (int frame = 0; frame < 3; frame++)
        {
            RenderFrame();
            Assert.Equal(3, pass.SubmittedTriangles);
        }

        scene.Camera.Position = new Vector3(0, 0, -7);
        scene.Camera.Target = new Vector3(0, 0, -1);
        for (int frame = 0; frame < 3; frame++)
        {
            RenderFrame();
        }
        Assert.Equal(4, pass.SubmittedTriangles);
        Assert.Equal(2, pool.ResidentPageCount);
        Assert.Equal(0, pool.PageFaultsLastFrame);
        if (device is VulkanRhiDevice vulkan)
        {
            Assert.Equal(0, vulkan.ValidationErrorCount);
        }
        pass.Dispose();
    }

    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void ColdThreeLevelCutStreamsFinalFrontierAndFallsBackByGroup(string backend)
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
        var pass = new VirtualizedGeometryPass(size, size) { ErrorThreshold = 10f };
        using var host = builder.AddRenderGraph(o => { o.Width = size; o.Height = size; o.EnableTemporalJitter = false; })
            .AddRenderPass(_ => pass).Build();
        host.Start();
        var device = host.Services.GetRequiredService<IRhiDevice>();
        var scene = host.Services.GetRequiredService<RendererSubsystem>().Scene;
        scene.Camera = CameraState.CreateDefault(size, size);
        scene.Camera.ProjectionType = CameraProjectionType.Perspective;
        scene.Camera.Position = new Vector3(0, 0, 3);
        scene.Camera.Target = new Vector3(0, 0, -1);
        pass.Initialize(device, host.Services.GetRequiredService<IShaderCompiler>(),
            CreateThreeLevelNearFarMesh(), maxResidentPages: 3);
        var pool = Assert.IsType<VirtualGeometryPagePool>(pass.PagePool);
        pool.MaxLoadsPerFrame = 1;

        host.RunFrames(1);
        device.WaitIdle();
        Assert.Equal(5, pass.SubmittedTriangles);
        Assert.Equal(2, pool.PageFaultsLastFrame);
        Assert.Equal(pool.RootPageCount + 1, pool.ResidentPageCount);

        host.RunFrames(1);
        device.WaitIdle();
        Assert.Equal(3, pass.SubmittedTriangles);
        Assert.Equal(1, pool.PageFaultsLastFrame);
        Assert.Equal(3, pool.ResidentPageCount);

        host.RunFrames(2);
        device.WaitIdle();
        Assert.Equal(3, pass.SubmittedTriangles);
        Assert.Equal(0, pool.PageFaultsLastFrame);
        if (device is VulkanRhiDevice vulkan)
        {
            Assert.Equal(0, vulkan.ValidationErrorCount);
        }
        pass.Dispose();
    }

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

        pass.BaseColor = new Vector4(0.9f, 0.12f, 0.08f, 1f);
        Capture();
        Assert.False(reference.AsSpan().SequenceEqual(pixels));
        pass.BaseColor = Vector4.One;
        Capture();
        Assert.True(reference.AsSpan().SequenceEqual(pixels));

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

    private static VirtualGeometryMesh CreateMixedClusterMesh()
    {
        const int leftChildCount = 32;
        const int rightChildCount = 33;
        int leafCount = leftChildCount + rightChildCount;
        var vertices = new AibouVertex[(leafCount + 2) * 3];
        var indices = new uint[vertices.Length];
        var clusters = new VirtualClusterNode[leafCount + 2];
        var parents = new uint[clusters.Length][];
        for (int clusterIndex = 0; clusterIndex < clusters.Length; clusterIndex++)
        {
            bool leaf = clusterIndex < leafCount;
            bool left = clusterIndex < leftChildCount || clusterIndex == leafCount;
            int rootIndex = leafCount + (left ? 0 : 1);
            float centerX = left ? -0.5f : 0.5f;
            float z = leaf && left ? 0.2f : 0f;
            Vector3 a = new(centerX - 0.4f, -0.7f, z);
            Vector3 b = new(centerX + 0.4f, -0.7f, z);
            Vector3 c = new(centerX, 0.7f, z);
            int vertex = clusterIndex * 3;
            vertices[vertex] = MakeVertex(a, left ? Vector2.Zero : new Vector2(0.75f));
            vertices[vertex + 1] = MakeVertex(b, left ? Vector2.Zero : new Vector2(0.75f));
            vertices[vertex + 2] = MakeVertex(c, left ? Vector2.Zero : new Vector2(0.75f));
            indices[vertex] = (uint)vertex;
            indices[vertex + 1] = (uint)(vertex + 1);
            indices[vertex + 2] = (uint)(vertex + 2);
            clusters[clusterIndex] = new VirtualClusterNode
            {
                BoundsCenter = new Vector3(centerX, 0, z),
                BoundsRadius = 1.5f,
                ParentBoundsCenter = new Vector3(centerX, 0, 0),
                ParentBoundsRadius = 1.5f,
                IndexOffset = (uint)vertex,
                TriangleCount = 1,
                SelfError = leaf ? 0 : clusterIndex == leafCount ? 100 : 0,
                ParentError = leaf ? 100 : float.MaxValue,
                LodLevel = leaf ? 0u : 1u,
                GroupId = leaf ? (uint)rootIndex : (uint)clusterIndex
            };
            parents[clusterIndex] = leaf ? [(uint)rootIndex] : [];
        }
        return new VirtualGeometryMesh
        {
            Vertices = vertices,
            Indices = indices,
            Clusters = clusters,
            ParentClustersByCluster = parents,
            MaxLodLevel = 1
        };
    }

    private static VirtualGeometryMesh CreateNearFarClusterMesh()
    {
        const int nearChildren = 2;
        const int farChildren = 3;
        int leafCount = nearChildren + farChildren;
        var vertices = new AibouVertex[(leafCount + 2) * 3];
        var indices = new uint[vertices.Length];
        var clusters = new VirtualClusterNode[leafCount + 2];
        var parents = new uint[clusters.Length][];
        for (int clusterIndex = 0; clusterIndex < clusters.Length; clusterIndex++)
        {
            bool leaf = clusterIndex < leafCount;
            bool near = clusterIndex < nearChildren || clusterIndex == leafCount;
            int rootIndex = leafCount + (near ? 0 : 1);
            float centerX = near ? -0.4f : 0.4f;
            float z = near ? 0f : -4f;
            Vector3 a = new(centerX - 0.12f, -0.12f, z);
            Vector3 b = new(centerX + 0.12f, -0.12f, z);
            Vector3 c = new(centerX, 0.12f, z);
            int vertex = clusterIndex * 3;
            vertices[vertex] = MakeVertex(a, Vector2.Zero);
            vertices[vertex + 1] = MakeVertex(b, Vector2.Zero);
            vertices[vertex + 2] = MakeVertex(c, Vector2.Zero);
            indices[vertex] = (uint)vertex;
            indices[vertex + 1] = (uint)(vertex + 1);
            indices[vertex + 2] = (uint)(vertex + 2);
            clusters[clusterIndex] = new VirtualClusterNode
            {
                BoundsCenter = new Vector3(centerX, 0, z),
                BoundsRadius = 0.2f,
                ParentBoundsCenter = new Vector3(centerX, 0, z),
                ParentBoundsRadius = 0.2f,
                IndexOffset = (uint)vertex,
                TriangleCount = 1,
                SelfError = leaf ? 0 : 1,
                ParentError = leaf ? 1 : float.MaxValue,
                LodLevel = leaf ? 0u : 1u,
                GroupId = leaf ? (uint)rootIndex : (uint)clusterIndex
            };
            parents[clusterIndex] = leaf ? [(uint)rootIndex] : [];
        }
        return new VirtualGeometryMesh
        {
            Vertices = vertices,
            Indices = indices,
            Clusters = clusters,
            ParentClustersByCluster = parents,
            MaxLodLevel = 1
        };
    }

    private static VirtualGeometryMesh CreateThreeLevelNearFarMesh()
    {
        const int nearLeafCount = 2;
        const int farLeafCount = 1;
        const int leafCount = nearLeafCount + farLeafCount;
        const int nearMiddle = leafCount;
        const int farMiddle = nearMiddle + 1;
        const int nearRoot = farMiddle + 1;
        const int farRoot = nearRoot + 1;
        int[] triangleCounts = [1, 1, 1, 1, 1, 1, 3];
        var vertices = new AibouVertex[triangleCounts.Sum() * 3];
        var indices = new uint[vertices.Length];
        var clusters = new VirtualClusterNode[triangleCounts.Length];
        var parents = new uint[clusters.Length][];
        int vertexOffset = 0;
        int indexOffset = 0;
        for (int clusterIndex = 0; clusterIndex < clusters.Length; clusterIndex++)
        {
            bool leaf = clusterIndex < leafCount;
            bool middle = clusterIndex is nearMiddle or farMiddle;
            bool near = clusterIndex < nearLeafCount || clusterIndex == nearMiddle || clusterIndex == nearRoot;
            int parent = clusterIndex < nearLeafCount ? nearMiddle :
                clusterIndex < leafCount ? farMiddle :
                clusterIndex == nearMiddle ? nearRoot :
                clusterIndex == farMiddle ? farRoot : -1;
            float centerX = near ? -0.4f : 0.4f;
            float z = near ? 0f : -4f;
            for (int triangle = 0; triangle < triangleCounts[clusterIndex]; triangle++)
            {
                Vector3 a = new(centerX - 0.12f, -0.12f, z);
                Vector3 b = new(centerX + 0.12f, -0.12f, z);
                Vector3 c = new(centerX, 0.12f, z);
                vertices[vertexOffset] = MakeVertex(a, Vector2.Zero);
                vertices[vertexOffset + 1] = MakeVertex(b, Vector2.Zero);
                vertices[vertexOffset + 2] = MakeVertex(c, Vector2.Zero);
                indices[indexOffset] = (uint)vertexOffset;
                indices[indexOffset + 1] = (uint)(vertexOffset + 1);
                indices[indexOffset + 2] = (uint)(vertexOffset + 2);
                vertexOffset += 3;
                indexOffset += 3;
            }
            uint groupId = leaf ? (uint)parent : middle ? (uint)(near ? nearRoot : farRoot) : (uint)clusterIndex;
            clusters[clusterIndex] = new VirtualClusterNode
            {
                BoundsCenter = new Vector3(centerX, 0, z),
                BoundsRadius = 0.2f,
                ParentBoundsCenter = new Vector3(centerX, 0, z),
                ParentBoundsRadius = 0.2f,
                IndexOffset = (uint)(indexOffset - triangleCounts[clusterIndex] * 3),
                TriangleCount = (uint)triangleCounts[clusterIndex],
                SelfError = clusterIndex switch
                {
                    nearMiddle => 3f,
                    farMiddle => 0.1f,
                    nearRoot => 4f,
                    farRoot => 10f,
                    _ => 0f
                },
                ParentError = leaf ? 3f : float.MaxValue,
                LodLevel = leaf ? 0u : middle ? 1u : 2u,
                GroupId = groupId
            };
            parents[clusterIndex] = parent >= 0 ? [(uint)parent] : [];
        }
        return new VirtualGeometryMesh
        {
            Vertices = vertices,
            Indices = indices,
            Clusters = clusters,
            ParentClustersByCluster = parents,
            MaxLodLevel = 2
        };
    }

    private static AibouVertex MakeVertex(Vector3 position, Vector2 uv) => new()
    {
        Position = position,
        Normal = Vector3.UnitZ,
        Color = Vector4.One,
        TexCoord = uv
    };

    private static Vector3 ReadPixel(byte[] pixels, uint width, int x, int y)
    {
        int offset = checked((y * (int)width + x) * 4);
        return new Vector3(pixels[offset], pixels[offset + 1], pixels[offset + 2]);
    }
}
