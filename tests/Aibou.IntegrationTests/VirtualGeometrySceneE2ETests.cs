using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Content.VirtualGeometry;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Rendering;
using Aibou.Rendering.VirtualGeometry;
using Aibou.Rhi;
using Aibou.Rhi.D3D12;
using Aibou.Rhi.Vulkan;
using Xunit;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
public sealed class VirtualGeometrySceneE2ETests
{
    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void RenderSceneVirtualGeometryUsesResidentClustersForInstances(string backend)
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
            builder.UseD3D12Rhi(o =>
            {
                o.InitialWidth = size;
                o.InitialHeight = size;
                o.AdapterPreference = RhiAdapterPreference.Software;
            });
        }
        else
        {
            builder.UseVulkanRhi(o =>
            {
                o.InitialWidth = size;
                o.InitialHeight = size;
                o.EnableValidation = true;
            });
        }
        using var host = builder
            .AddContentSystem()
            .AddStandard3DRenderer(o =>
            {
                o.Width = size;
                o.Height = size;
                o.ShadowMapSize = 128;
                o.EnableSky = false;
                o.EnableSsao = false;
                o.EnableProbeGi = false;
                o.EnableBloom = false;
                o.EnableFxaa = false;
                o.EnableTemporalJitter = false;
                o.EnableDepthPrePass = true;
            })
            .Build();

        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var device = host.Services.GetRequiredService<IRhiDevice>();
        var content = host.Services.GetRequiredService<ContentManager>();
        renderer.Scene.Camera.Position = new Vector3(0f, 0f, 3f);
        renderer.Scene.Camera.Target = Vector3.Zero;
        renderer.Scene.SunLight = new DirectionalLight
        {
            Direction = -Vector3.UnitZ,
            Color = Vector3.One,
            Intensity = 1f,
            CastsShadows = true
        };
        renderer.Scene.SpotLightCount = 1;
        renderer.Scene.SpotLights[0] = SpotLight.Create(
            new Vector3(0f, 0f, 3f), -Vector3.UnitZ, 8f, 0.35f, 0.65f, Vector3.One, 8f);
        renderer.Scene.SpotLights[0].CastShadows = true;
        renderer.Scene.CacheLocalShadows = true;

        VirtualGeometryMesh dag = CreateDag();
        var pageTable = VirtualGeometryPageTable.Build(dag);
        Assert.True(dag.MaxLodLevel > 0);
        Assert.True(pageTable.Pages.Length > pageTable.RootPageCount);
        var pool = new VirtualGeometryPagePool(dag, pageTable, maxResidentPages: pageTable.Pages.Length)
        {
            MaxLoadsPerFrame = 0
        };
        AssetHandle<AibouMaterial> red = content.RegisterMaterial(new AibouMaterial
        {
            Name = "VirtualGeometrySceneRed",
            Scalars = { [MaterialParameterNames.Roughness] = 0.8f },
            Vectors =
            {
                [MaterialParameterNames.BaseColor] = new Vector4(0.95f, 0.04f, 0.03f, 1f),
                [MaterialParameterNames.Emissive] = new Vector4(0.16f, 0.01f, 0.01f, 0f)
            }
        });
        AssetHandle<AibouMaterial> blue = content.RegisterMaterial(new AibouMaterial
        {
            Name = "VirtualGeometrySceneBlue",
            Scalars = { [MaterialParameterNames.Roughness] = 0.8f },
            Vectors =
            {
                [MaterialParameterNames.BaseColor] = new Vector4(0.03f, 0.08f, 0.95f, 1f),
                [MaterialParameterNames.Emissive] = new Vector4(0.01f, 0.02f, 0.16f, 0f)
            }
        });

        uint left = renderer.Scene.AddVirtualGeometryInstance(
            dag, pool, red, Matrix4x4.CreateTranslation(-0.72f, 0f, 0f));
        uint right = renderer.Scene.AddVirtualGeometryInstance(
            dag, pool, blue, Matrix4x4.CreateTranslation(0.72f, 0f, 0f));
        uint occluder = renderer.Scene.AddVirtualGeometryInstance(
            dag, pool, red,
            Matrix4x4.CreateScale(0.42f) * Matrix4x4.CreateTranslation(0.72f, 0f, 0.2f));

        host.RunFrames(1);
        Assert.True(renderer.VirtualGeometryUploadedBytesLastFrame > 0,
            "Cold virtual geometry pages should upload into the bounded resident buffers.");
        host.RunFrames(3);
        Assert.Equal(0, renderer.VirtualGeometryUploadedBytesLastFrame);
        device.WaitIdle();
        byte[] beforeMove = new byte[size * size * 4];
        Assert.True(device.TryReadbackTexture2D(device.GetBackBufferTexture(), beforeMove, out _, out _));
        Assert.True(CountPixels(beforeMove, static (r, g, b) => r > g * 2 && r > b * 2) > 25,
            "The virtual red material should shade selected resident clusters.");
        Assert.True(CountPixels(beforeMove, static (r, g, b) => b > r * 2 && b > g * 2) > 25,
            "The second virtual instance should use its own ordinary blue material.");
        Assert.True(Pixel(beforeMove, size, 90, 64).R > Pixel(beforeMove, size, 108, 64).R,
            "The closer red virtual instance must win the overlapping scene-depth test while blue remains visible around it.");
        Assert.InRange(pool.ResidentPageCount, pool.RootPageCount, pool.MaxResidentPages);
        Assert.Equal(dag.MaxLodLevel, pool.SelectedLod);
        Assert.Equal(0, pool.TotalPagesLoaded);
        Assert.True(renderer.ShadowDrawsLastFrame > 0, "Virtual geometry must participate in scene shadow cascades.");
        Assert.True(renderer.LocalShadowRedraws > 1,
            "Virtual casters must bypass the local-shadow cache and redraw across repeated frames.");
        Assert.True(renderer.LocalShadowCacheHits == 0,
            "The cached local-shadow atlas must not be reused while virtual casters are active.");

        CameraState nearViewCamera = MakeCamera(new Vector3(0f, 0f, 3f), 100f, size);
        CameraState farViewCamera = MakeCamera(new Vector3(0f, 0f, 40f), 1000f, size);
        renderer.Scene.ViewCount = 2;
        renderer.Scene.Views[0] = RenderView.FromCamera(in nearViewCamera);
        renderer.Scene.Views[1] = RenderView.FromCamera(in farViewCamera);
        pool.MaxLoadsPerFrame = 1;
        long pagesLoadedBeforePressure = pool.TotalPagesLoaded;
        host.RunFrames(1);
        Assert.True(pool.TotalPagesLoaded - pagesLoadedBeforePressure == 1,
            "Multiple shadow, depth, color, and view passes must share one per-pool page-admission budget per frame.");
        Assert.True(renderer.VirtualGeometryUploadedBytesLastFrame > 0,
            "Newly admitted pages must invalidate their GPU slot cache and upload.");
        pool.MaxLoadsPerFrame = 64;
        host.RunFrames(7);

        int farViewCut = pool.SelectedLod;
        renderer.Scene.Views[0] = RenderView.FromCamera(in farViewCamera);
        renderer.Scene.Views[1] = RenderView.FromCamera(in nearViewCamera);
        host.RunFrames(1);
        int nearViewCut = pool.SelectedLod;
        Assert.True(nearViewCut < farViewCut,
            "A shared page pool must evaluate the active view camera and select a finer cut for the nearer view, independent of instance transforms.");

        renderer.Scene.ViewCount = 0;
        pool.MaxLoadsPerFrame = 0;
        host.RunFrames(3);
        Assert.Equal(0, renderer.VirtualGeometryUploadedBytesLastFrame);

        renderer.Scene.Camera.Position = new Vector3(0.1f, 0f, 3.1f);
        host.RunFrames(1);
        Assert.True(renderer.VirtualGeometryUploadedBytesLastFrame == 0,
            "A warm camera transform should not cause page-buffer re-uploads.");

        Assert.True(renderer.Scene.UpdateVirtualGeometryTransform(
            left, Matrix4x4.CreateTranslation(-0.25f, 0f, 0f)));
        host.RunFrames(1);
        Assert.True(renderer.LocalShadowRedraws > 1,
            "Moving a virtual caster must continue to redraw rather than reuse a stale cached atlas.");
        device.WaitIdle();
        byte[] afterMove = new byte[size * size * 4];
        Assert.True(device.TryReadbackTexture2D(device.GetBackBufferTexture(), afterMove, out _, out _));
        Assert.False(beforeMove.AsSpan().SequenceEqual(afterMove),
            "Updating a virtual instance must update its rendered pose and temporal history.");
        Assert.True(renderer.Scene.RemoveVirtualGeometryInstance(occluder));
        Assert.True(renderer.Scene.RemoveVirtualGeometryInstance(left));
        Assert.True(renderer.Scene.RemoveVirtualGeometryInstance(right));
        Assert.False(renderer.Scene.UpdateVirtualGeometryTransform(occluder, Matrix4x4.Identity));
        int redrawsBeforeVirtualRemoval = renderer.LocalShadowRedraws;
        host.RunFrames(4);
        Assert.Equal(0, renderer.Scene.ActiveVirtualGeometryInstanceCount);
        Assert.True(renderer.LocalShadowRedraws > redrawsBeforeVirtualRemoval,
            "Removing virtual casters must invalidate the bypassed atlas contents before caching resumes.");
        int hitsBeforeCacheResume = renderer.LocalShadowCacheHits;
        host.RunFrames(1);
        Assert.True(renderer.LocalShadowCacheHits > hitsBeforeCacheResume,
            "Local-shadow caching may resume once no virtual caster remains.");

        uint replacement = renderer.Scene.AddVirtualGeometryInstance(
            dag, pool, red, Matrix4x4.CreateTranslation(-0.72f, 0f, 0f));
        host.RunFrames(1);
        Assert.True(renderer.VirtualGeometryUploadedBytesLastFrame > 0,
            "Re-adding after the deferred pool cleanup must rebuild the resident page cache.");
        Assert.True(renderer.Scene.RemoveVirtualGeometryInstance(replacement));

        if (device is VulkanRhiDevice vulkan)
        {
            Assert.Equal(0, vulkan.ValidationErrorCount);
        }
    }

    private static VirtualGeometryMesh CreateDag()
    {
        const int subdivisions = 10;
        var vertices = new AibouVertex[(subdivisions + 1) * (subdivisions + 1)];
        var indices = new uint[subdivisions * subdivisions * 6];
        for (int y = 0; y <= subdivisions; y++)
        {
            for (int x = 0; x <= subdivisions; x++)
            {
                float u = (float)x / subdivisions;
                float v = (float)y / subdivisions;
                vertices[y * (subdivisions + 1) + x] = Vertex(
                    new(-0.55f + u * 1.1f, -0.55f + v * 1.1f, 0f), new(u, v));
            }

        }
        int nextIndex = 0;
        for (int y = 0; y < subdivisions; y++)
        {
            for (int x = 0; x < subdivisions; x++)
            {
                uint lowerLeft = (uint)(y * (subdivisions + 1) + x);
                uint lowerRight = lowerLeft + 1;
                uint upperLeft = lowerLeft + (uint)subdivisions + 1;
                uint upperRight = upperLeft + 1;
                indices[nextIndex++] = lowerLeft;
                indices[nextIndex++] = lowerRight;
                indices[nextIndex++] = upperRight;
                indices[nextIndex++] = lowerLeft;
                indices[nextIndex++] = upperRight;
                indices[nextIndex++] = upperLeft;
            }
        }
        var source = new AibouMesh
        {
            Name = "VirtualSceneQuad",
            Vertices = vertices,
            Indices = indices,
            Bounds = new BoundingBox(new(-0.55f, -0.55f, 0f), new(0.55f, 0.55f, 0f))
        };
        return ClusterDagBuilder.Build(source);
    }

    private static CameraState MakeCamera(Vector3 position, float farPlane, uint size)
    {
        var camera = new CameraState
        {
            Position = position,
            Target = Vector3.Zero,
            Up = Vector3.UnitY,
            FovYRadians = MathF.PI / 3f,
            NearPlane = 0.1f,
            FarPlane = farPlane,
            ViewportWidth = size,
            ViewportHeight = size
        };
        camera.UpdateMatrices(0, enableJitter: false);
        return camera;
    }

    private static AibouVertex Vertex(Vector3 position, Vector2 uv) => new()
    {
        Position = position,
        Normal = Vector3.UnitZ,
        TexCoord = uv,
        Color = Vector4.One
    };

    private static int CountPixels(byte[] rgba, Func<int, int, int, bool> match)
    {
        int count = 0;
        for (int i = 0; i < rgba.Length; i += 4)
        {
            if (match(rgba[i], rgba[i + 1], rgba[i + 2]))
            {
                count++;
            }
        }
        return count;
    }

    private static (byte R, byte G, byte B) Pixel(byte[] rgba, uint width, int x, int y)
    {
        int offset = (y * (int)width + x) * 4;
        return (rgba[offset], rgba[offset + 1], rgba[offset + 2]);
    }
}
