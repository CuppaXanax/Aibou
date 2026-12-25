using System.Numerics;
using Aibou.Rendering;
using Aibou.Rendering.Dynamic;
using Aibou.Rendering.Rays;
using Aibou.Rendering.Reference;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;
using Xunit;

namespace Aibou.UnitTests;

public sealed class DynamicLightingRendererTests
{
    [Fact]
    public void DesktopResolveIsOptInAndDoesNotRequireHardwareRays()
    {
        var options = new RendererOptions { UseDefault3DPasses = true };
        var tier = new RendererShaderTier("desktop", rayTracing: false);
        bool Includes() => RendererBuiltInShaderRequests.ForRenderer(options, tier, RhiShaderTarget.Hlsl6_6)
            .Any(request => request.EntryPoint == "DynamicLightingCS");
        Assert.False(Includes());
        Assert.DoesNotContain("enableDynamicLighting", RendererShaderConfiguration.GetCookRelevantOptions(options).Keys);
        options.EnableDynamicLighting = true;
        Assert.True(Includes());
        Assert.Equal("true", RendererShaderConfiguration.GetCookRelevantOptions(options)["enableDynamicLighting"]);
        Assert.False(RendererPassPlan.Create(options, tier, true, RhiShaderTarget.Wgsl)
            .Contains(RendererPassPlan.RendererPassFlags.DynamicLighting));
        options.UseDefault3DPasses = false;
        Assert.False(Includes());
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
}
