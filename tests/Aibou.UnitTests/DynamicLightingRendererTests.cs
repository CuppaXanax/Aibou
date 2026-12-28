using System.Numerics;
using Aibou.Content;
using Aibou.Core.Memory;
using Aibou.Rendering;
using Aibou.Rendering.Dynamic;
using Aibou.Rendering.Passes;
using Aibou.Rendering.Rays;
using Aibou.Rendering.Reference;
using Aibou.Rendering.Shaders;
using Aibou.RHI;
using Aibou.RHI.D3D12;
using Aibou.RHI.Vulkan;
using Xunit;

namespace Aibou.UnitTests;

public sealed class DynamicLightingRendererTests
{
    [Fact]
    public void DynamicTransportKeepsBindlessComputeTraversalWithoutHardwareRayQueries()
    {
        var options = new RendererOptions { UseDefault3DPasses = true };
        var unsupportedTier = new RendererShaderTier("desktop", rayTracing: false);
        var computeTier = new RendererShaderTier(
            "compute", meshShaders: false, rayTracing: false, shaderModel66: true, bindlessResources: true);
        var rayTier = new RendererShaderTier(
            "raytracing", meshShaders: false, rayTracing: true, shaderModel66: true, bindlessResources: true);
        bool Includes(RendererShaderTier shaderTier) =>
            RendererBuiltInShaderRequests.ForRenderer(options, shaderTier, RHIShaderTarget.Hlsl6_6)
                .Any(request => request.EntryPoint == "PathTraceCS");
        Assert.False(Includes(unsupportedTier));
        Assert.DoesNotContain("enableDynamicLighting", RendererShaderConfiguration.GetCookRelevantOptions(options).Keys);
        options.EnableDynamicLighting = true;
        options.AddPathTracing();
        Assert.False(Includes(unsupportedTier));
        Assert.True(Includes(computeTier));
        Assert.True(Includes(rayTier));
        ShaderCompileRequest computeRequest = RendererBuiltInShaderRequests.ForRenderer(
            options, computeTier, RHIShaderTarget.Hlsl6_6)
            .Single(request => request.Name == "AibouDynamicTransportComputeCS");
        Assert.Equal("1", computeRequest.Defines!["AIBOU_COMPUTE_TRAVERSAL"]);
        Assert.DoesNotContain("AIBOU_RAY_QUERY", computeRequest.Defines.Keys);
        Assert.Equal("true", RendererShaderConfiguration.GetCookRelevantOptions(options)["enableDynamicLighting"]);
        options.ForceDynamicLightingComputeTraversalForTests = true;
        ShaderCompileRequest packagedRayRequest = RendererBuiltInShaderRequests.ForRenderer(
            options, rayTier, RHIShaderTarget.Hlsl6_6)
            .Single(request => request.Name == "AibouDynamicTransportRayQueryCS");
        Assert.Equal("1", packagedRayRequest.Defines!["AIBOU_RAY_QUERY"]);
        RendererPassPlan fallbackPlan = RendererPassPlan.Create(
            options, unsupportedTier, true, RHIShaderTarget.Hlsl6_6);
        RendererPassPlan computePlan = RendererPassPlan.Create(
            options, computeTier, true, RHIShaderTarget.Hlsl6_6);
        Assert.False(fallbackPlan.Contains(RendererPassPlan.RendererPassFlags.DynamicLighting));
        Assert.True(computePlan.Contains(RendererPassPlan.RendererPassFlags.DynamicLighting),
            "Bindless Shader Model 6.6 HLSL tiers must retain GPU compute traversal without ray queries.");
        Assert.True(fallbackPlan.Contains(RendererPassPlan.RendererPassFlags.MainGeometry),
            "Unsupported ray-query devices must retain the standard raster-lighting path.");
        Assert.False(RendererPassPlan.Create(options, computeTier, true, RHIShaderTarget.Wgsl)
            .Contains(RendererPassPlan.RendererPassFlags.DynamicLighting));
        Assert.True(RendererPassPlan.Create(options, rayTier, true, RHIShaderTarget.Hlsl6_6)
            .Contains(RendererPassPlan.RendererPassFlags.DynamicLighting));
        Assert.False(RendererPassPlan.Create(options, rayTier, false, RHIShaderTarget.Hlsl6_6)
            .Contains(RendererPassPlan.RendererPassFlags.DynamicLighting),
            "Without a shader compiler the renderer must retain raster lighting.");
        options.UseDefault3DPasses = false;
        Assert.False(Includes(unsupportedTier));
    }

    [Fact]
    public void RayQueryAndComputeTraversalShaderPermutationsCompileOfflineWithDxc()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10))
        {
            throw Xunit.Sdk.SkipException.ForSkip("Offline DXC permutation validation requires Windows 10 or later.");
        }

        var options = new RendererOptions { EnableDynamicLighting = true };
        options.AddPathTracing();
        var computeTier = new RendererShaderTier(
            "compute", meshShaders: false, rayTracing: false, shaderModel66: true, bindlessResources: true);
        var rayTier = new RendererShaderTier(
            "raytracing", meshShaders: false, rayTracing: true, shaderModel66: true, bindlessResources: true);
        string cacheDirectory = Path.Combine(AppContext.BaseDirectory, "dynamic-lighting-dxc-cache");
        DxcShaderCompiler compiler;
        try
        {
            compiler = new DxcShaderCompiler(cacheDirectory: cacheDirectory);
        }
        catch (FileNotFoundException exception)
        {
            throw Xunit.Sdk.SkipException.ForSkip(exception.Message);
        }

        ShaderCompileRequest computeRequest = RendererBuiltInShaderRequests.ForRenderer(
            options, computeTier, RHIShaderTarget.Hlsl6_6)
            .Single(request => request.Name == "AibouDynamicTransportComputeCS");
        ShaderCompileRequest rayRequest = RendererBuiltInShaderRequests.ForRenderer(
            options, rayTier, RHIShaderTarget.Hlsl6_6)
            .Single(request => request.Name == "AibouDynamicTransportRayQueryCS");

        try
        {
            Assert.NotEmpty(compiler.Compile(computeRequest).Bytecode);
            Assert.NotEmpty(compiler.Compile(rayRequest).Bytecode);
        }
        finally
        {
            if (Directory.Exists(cacheDirectory))
            {
                Directory.Delete(cacheDirectory, recursive: true);
            }
        }
    }

    [Fact]
    public void RayQueryAndComputeTraversalShaderPermutationsCompileOfflineToSpirvWhenAvailable()
    {
        var options = new RendererOptions { EnableDynamicLighting = true };
        options.AddPathTracing();
        var computeTier = new RendererShaderTier(
            "compute", meshShaders: false, rayTracing: false, shaderModel66: true, bindlessResources: true);
        var rayTier = new RendererShaderTier(
            "raytracing", meshShaders: false, rayTracing: true, shaderModel66: true, bindlessResources: true);
        string cacheDirectory = Path.Combine(AppContext.BaseDirectory, "dynamic-lighting-spirv-cache");
        SpirvDxcShaderCompiler compiler;
        try
        {
            compiler = new SpirvDxcShaderCompiler(cacheDirectory: cacheDirectory);
        }
        catch (FileNotFoundException exception)
        {
            throw Xunit.Sdk.SkipException.ForSkip(exception.Message);
        }

        ShaderCompileRequest computeRequest = RendererBuiltInShaderRequests.ForRenderer(
            options, computeTier, RHIShaderTarget.Hlsl6_6)
            .Single(request => request.Name == "AibouDynamicTransportComputeCS");
        ShaderCompileRequest rayRequest = RendererBuiltInShaderRequests.ForRenderer(
            options, rayTier, RHIShaderTarget.Hlsl6_6)
            .Single(request => request.Name == "AibouDynamicTransportRayQueryCS");

        try
        {
            Assert.NotEmpty(compiler.Compile(computeRequest).Bytecode);
            Assert.NotEmpty(compiler.Compile(rayRequest).Bytecode);
        }
        finally
        {
            if (Directory.Exists(cacheDirectory))
            {
                Directory.Delete(cacheDirectory, recursive: true);
            }
        }
    }

    [Fact]
    public void ViewHistoryCannotAliasAndRejectedSceneKeepsPreviousSnapshot()
    {
        var scene = new RenderScene();
        using var renderer = new DynamicLightingRenderer(4, 4);
        scene.SetDynamicLighting(0, renderer);
        Assert.Throws<ArgumentException>(() => scene.SetDynamicLighting(1, renderer));
        scene.SetDynamicLighting(0, null);
        scene.SetDynamicLighting(1, renderer);
        Assert.Null(scene.GetDynamicLighting(0));
        Assert.Same(renderer, scene.GetDynamicLighting(1));
        var camera = CameraState.CreateDefault(4, 4);
        Assert.Throws<InvalidOperationException>(() => renderer.Render(camera));
        renderer.SetScene(new PathScene([], [], Vector3.UnitY));
        Assert.Throws<ArgumentOutOfRangeException>(() => renderer.SetScene(new PathScene([], [], Vector3.UnitX),
            surfaces: [new DynamicSurface(1, Opacity: float.NaN)]));
        renderer.Render(camera);
        Assert.Equal(Vector3.UnitY, renderer.Pixels[0]);
    }

    [Fact]
    public void WarmFramesPreserveLinearHdrAndAllocateNothing()
    {
        static RayVertex Vertex(float x, float y) =>
            new(new Vector3(x, y, 0), Vector3.UnitZ, Vector4.UnitX, Vector2.Zero, Vector4.One);
        var plane = new RayTriangle(1, 0, Vertex(-10, -10), Vertex(10, -10), Vertex(0, 10), new RaySurface(1));
        var emission = new Vector3(4f, 2f, 0.5f);
        var scene = new PathScene([plane], [new PathMaterial(1, Vector3.Zero, Emission: emission)], Vector3.Zero);
        var camera = CameraState.CreateDefault(4, 4);
        camera.Position = Vector3.UnitZ;
        camera.Target = Vector3.Zero;
        using var renderer = new DynamicLightingRenderer(4, 4);
        renderer.SetScene(scene);
        renderer.Render(camera);
        renderer.Render(camera);
        long before = GC.GetAllocatedBytesForCurrentThread();
        renderer.Render(camera);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, allocated);
        Assert.Equal(16, renderer.HistoryAccepted);
        Assert.Equal(emission, renderer.Pixels[0]);
        Assert.InRange(Vector4.Distance(new Vector4(emission, 1), renderer.Packed[0]), 0f, 1e-6f);
        Assert.Equal(new Vector4(Vector3.UnitZ, 1), renderer.Packed[1]);
    }

    [Fact]
    public void BoundSceneRefreshComparesLightsWithoutAllocations()
    {
        using var content = new ContentManager(new ContentSystemOptions(), new MemoryBudgetTracker());
        var scene = new RenderScene { PointLightCount = 1 };
        scene.PointLights[0] = PointLight.Create(Vector3.One, 8f, Vector3.One, 2f);
        using var renderer = new DynamicLightingRenderer(4, 4);
        renderer.BindScene(scene, content);
        for (int i = 0; i < 16; i++)
        {
            renderer.RefreshBoundScene();
        }

        for (int i = 0; i < 16; i++)
        {
            scene.PointLights[0] = PointLight.Create(Vector3.One, 8f, Vector3.One, i + 1f);
            renderer.RefreshBoundScene();
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 64; i++)
        {
            scene.PointLights[0] = PointLight.Create(Vector3.One, 8f, Vector3.One, (i & 1) + 1f);
            renderer.RefreshBoundScene();
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void InvalidBoundLightEditPreservesThePreviousCpuWorldAndSnapshots()
    {
        using var content = new ContentManager(new ContentSystemOptions(), new MemoryBudgetTracker());
        var scene = new RenderScene { PointLightCount = 1 };
        PointLight validLight = PointLight.Create(Vector3.One, 8f, Vector3.One, 2f);
        scene.PointLights[0] = validLight;
        using var renderer = new DynamicLightingRenderer(4, 4);
        renderer.BindScene(scene, content);
        renderer.Render(CameraState.CreateDefault(4, 4));
        PathScene? previousScene = renderer.CurrentScene;

        scene.PointLights[0] = PointLight.Create(Vector3.One, 8f, Vector3.One, float.NaN);
        Assert.Throws<ArgumentException>(() => renderer.RefreshBoundScene());

        Assert.Same(previousScene, renderer.CurrentScene);
        Assert.Equal(validLight, renderer.PointLights[0]);
        renderer.Render(CameraState.CreateDefault(4, 4));
        Assert.Equal(16, renderer.Pixels.Length);
    }

    [Fact]
    public void StructuredCameraMatricesPreserveSystemNumericsRowVectors()
    {
        Matrix4x4 matrix =
            Matrix4x4.CreateRotationY(0.37f) *
            Matrix4x4.CreateTranslation(2f, -3f, 4f);
        Span<Vector4> rows = stackalloc Vector4[4];
        DynamicLightingGpuResources.StoreMatrix(rows, matrix);
        Vector4 input = new(0.25f, -0.5f, 0.75f, 1f);
        Vector4 shaderRowTransform =
            rows[0] * input.X +
            rows[1] * input.Y +
            rows[2] * input.Z +
            rows[3] * input.W;

        Assert.InRange(Vector4.Distance(shaderRowTransform, Vector4.Transform(input, matrix)), 0f, 1e-6f);
    }

    [Fact]
    public void BvhMetadataPreservesWideIndicesAndMissTraversalAlwaysAdvances()
    {
        static RayVertex Vertex(float x, float y, float z) =>
            new(new Vector3(x, y, z), Vector3.UnitZ, Vector4.UnitX, Vector2.Zero, Vector4.One);

        RayTriangle[] triangles =
        [
            new(1, 0, Vertex(-3f, 0f, 0f), Vertex(-2f, 0f, 0f), Vertex(-2.5f, 1f, 0f), new RaySurface(1)),
            new(2, 0, Vertex(0f, 0f, 0f), Vertex(1f, 0f, 0f), Vertex(0.5f, 1f, 0f), new RaySurface(1)),
            new(3, 0, Vertex(4f, 0f, 0f), Vertex(5f, 0f, 0f), Vertex(4.5f, 1f, 0f), new RaySurface(1))
        ];
        Vector4[] bvh = DynamicLightingGpuResources.BuildBvhData(triangles);
        var original = bvh.ToArray();
        triangles[1] = triangles[1] with { A = Vertex(-8f, -2f, 1f), C = Vertex(7f, 2f, 3f) };
        DynamicLightingGpuResources.RefitBvhData(bvh, triangles);
        Assert.Equal(new Vector4(-8f, -2f, 0f, 0f) - new Vector4(new Vector3(1e-5f), 0f), bvh[0]);
        Assert.Equal(new Vector4(7f, 2f, 3f, 0f) + new Vector4(new Vector3(1e-5f), 0f), bvh[1]);
        for (int i = 2; i < bvh.Length; i += 3)
        {
            Assert.Equal(original[i], bvh[i]);
        }
        uint nodeCount = checked((uint)(bvh.Length / 3));
        Assert.Equal(5u, nodeCount);
        for (uint node = 0; node < nodeCount; node++)
        {
            Vector4 metadata = bvh[checked((int)(node * 3u + 2u))];
            uint escapeNode = DynamicLightingGpuResources.DecodeBvhIndex(metadata.Z);
            Assert.InRange(escapeNode, node + 1u, nodeCount);
            Assert.Equal(
                escapeNode,
                DynamicLightingGpuResources.NextBvhNodeOnMiss(node, metadata.Z, nodeCount));
            if (metadata.Y > 0.5f)
            {
                Assert.InRange(
                    DynamicLightingGpuResources.DecodeBvhIndex(metadata.X),
                    0u,
                    checked((uint)triangles.Length - 1u));
            }
        }

        const uint widePrimitive = 0x0100_0001u;
        const uint wideEscape = 0x0200_0003u;
        Vector4 wideMetadata = DynamicLightingGpuResources.EncodeBvhMetadata(
            widePrimitive, isLeaf: true, wideEscape);
        Assert.Equal(widePrimitive, DynamicLightingGpuResources.DecodeBvhIndex(wideMetadata.X));
        Assert.Equal(wideEscape, DynamicLightingGpuResources.DecodeBvhIndex(wideMetadata.Z));
        Assert.Equal(
            wideEscape,
            DynamicLightingGpuResources.NextBvhNodeOnMiss(
                widePrimitive, wideMetadata.Z, 0x0200_0004u));

        float selfLoop = BitConverter.UInt32BitsToSingle(7u);
        float outOfRange = BitConverter.UInt32BitsToSingle(99u);
        Assert.Equal(8u, DynamicLightingGpuResources.NextBvhNodeOnMiss(7u, selfLoop, 16u));
        Assert.Equal(8u, DynamicLightingGpuResources.NextBvhNodeOnMiss(7u, outOfRange, 16u));
    }
}
