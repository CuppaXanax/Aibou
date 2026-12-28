using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Content.VirtualGeometry;
using Aibou.Core.Deformation;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.GameTest.Rendering;
using Aibou.Rendering;
using Aibou.Rendering.VirtualGeometry;
using Aibou.RHI;
using Aibou.RHI.D3D12;
using Aibou.RHI.Vulkan;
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
            builder.UseD3D12RHI(o =>
            {
                o.InitialWidth = size;
                o.InitialHeight = size;
                o.AdapterPreference = RHIAdapterPreference.Software;
            });
        }
        else
        {
            builder.UseVulkanRHI(o =>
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
                o.AddVirtualGeometry();
            })
            .Build();

        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var device = host.Services.GetRequiredService<IRHIDevice>();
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
        Assert.True(renderer.Draws.VirtualGeometryUploadedBytesLastFrame > 0,
            "Cold virtual geometry pages should upload into the bounded resident buffers.");
        host.RunFrames(3);
        Assert.Equal(0, renderer.Draws.VirtualGeometryUploadedBytesLastFrame);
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
        Assert.True(renderer.Draws.VirtualGeometryUploadedBytesLastFrame > 0,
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
        Assert.Equal(0, renderer.Draws.VirtualGeometryUploadedBytesLastFrame);

        renderer.Scene.Camera.Position = new Vector3(0.1f, 0f, 3.1f);
        host.RunFrames(1);
        Assert.True(renderer.Draws.VirtualGeometryUploadedBytesLastFrame == 0,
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
        Assert.True(renderer.Draws.VirtualGeometryUploadedBytesLastFrame > 0,
            "Re-adding after the deferred pool cleanup must rebuild the resident page cache.");
        Assert.True(renderer.Scene.RemoveVirtualGeometryInstance(replacement));

        if (device is VulkanRHIDevice vulkan)
        {
            Assert.Equal(0, vulkan.ValidationErrorCount);
        }
    }

    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void RenderSceneDeformingVirtualGeometryAnimatesSkeletalAndMorphWithBoundedPaging(string backend)
    {
        (bool available, string detail) = PrismGpuFixture.ProbeBackend(backend);
        if (!available)
        {
            throw Xunit.Sdk.SkipException.ForSkip(detail);
        }

        const uint size = 128;
        var provider = new AnimatedVirtualGeometryDeformationProvider();
        var builder = AibouHostBuilder.Create();
        if (backend == "d3d12")
        {
            builder.UseD3D12RHI(o =>
            {
                o.InitialWidth = size;
                o.InitialHeight = size;
            });
        }
        else
        {
            builder.UseVulkanRHI(o =>
            {
                o.InitialWidth = size;
                o.InitialHeight = size;
                o.EnableValidation = true;
            });
        }
        using var host = builder
            .AddContentSystem()
            .AddSingleton<IDeformationProvider>(provider)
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
                o.AddVirtualGeometry();
            })
            .Build();

        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var device = host.Services.GetRequiredService<IRHIDevice>();
        var content = host.Services.GetRequiredService<ContentManager>();
        renderer.Scene.Camera.Position = new Vector3(0f, 0f, 4.2f);
        renderer.Scene.Camera.Target = Vector3.Zero;
        renderer.Scene.SunLight = new DirectionalLight
        {
            Direction = -Vector3.UnitZ,
            Color = Vector3.One,
            Intensity = 1f,
            CastsShadows = true
        };

        VirtualGeometryMesh dag = CreateDeformableDag();
        Assert.True(dag.IsDeformable);
        Assert.True(dag.HasSkinning);
        Assert.True(dag.HasMorphTargets);
        Assert.True(dag.MaxLodLevel > 0);

        var pageTable = VirtualGeometryPageTable.Build(dag, clustersPerPage: 1);
        Assert.True(pageTable.Pages.Length > pageTable.RootPageCount);
        var pool = new VirtualGeometryPagePool(dag, pageTable, maxResidentPages: pageTable.Pages.Length)
        {
            MaxLoadsPerFrame = 64
        };

        AssetHandle<AibouMaterial> orange = content.RegisterMaterial(new AibouMaterial
        {
            Name = "VirtualGeometryDeformOrange",
            Scalars = { [MaterialParameterNames.Roughness] = 0.7f },
            Vectors =
            {
                [MaterialParameterNames.BaseColor] = new Vector4(0.95f, 0.35f, 0.05f, 1f),
                [MaterialParameterNames.Emissive] = new Vector4(0.20f, 0.07f, 0.01f, 0f)
            }
        });
        AssetHandle<AibouMaterial> cyan = content.RegisterMaterial(new AibouMaterial
        {
            Name = "VirtualGeometryDeformCyan",
            Scalars = { [MaterialParameterNames.Roughness] = 0.7f },
            Vectors =
            {
                [MaterialParameterNames.BaseColor] = new Vector4(0.05f, 0.80f, 0.95f, 1f),
                [MaterialParameterNames.Emissive] = new Vector4(0.01f, 0.16f, 0.20f, 0f)
            }
        });

        var handleA = new DeformationHandle(1);
        var handleB = new DeformationHandle(2);
        // Pose 0: instance A on left (skeletal offset -0.75), instance B on right (+0.75), zero morph.
        provider.SetPose(handleA, xOffset: -0.75f, yShear: 0f, morphStretch: 0f, resetHistory: true);
        provider.SetPose(handleB, xOffset: 0.75f, yShear: 0f, morphStretch: 0f, resetHistory: true);

        // Rest mesh sits at origin, while world transform is also identity: all horizontal placement
        // comes from skeletal bone matrices, exercising deformed bounds and culling.
        uint instA = renderer.Scene.AddVirtualGeometryInstance(
            dag, pool, orange, Matrix4x4.Identity, deformation: handleA);
        uint instB = renderer.Scene.AddVirtualGeometryInstance(
            dag, pool, cyan, Matrix4x4.Identity, deformation: handleB);

        host.RunFrames(1);
        Assert.True(renderer.Draws.VirtualGeometryUploadedBytesLastFrame > 0,
            "Cold deformable virtual geometry pages should upload into bounded resident buffers.");
        host.RunFrames(3);
        Assert.Equal(0, renderer.Draws.VirtualGeometryUploadedBytesLastFrame);
        Assert.True(renderer.ShadowDrawsLastFrame > 0,
            "Deforming virtual geometry must participate in scene shadow cascades.");

        device.WaitIdle();
        byte[] pose0 = new byte[size * size * 4];
        Assert.True(device.TryReadbackTexture2D(device.GetBackBufferTexture(), pose0, out _, out _));
        SaveCaptureIfRequested(pose0, size, $"virtual-geometry-deform-pose0-{backend}.png");
        int orangeCount0 = CountPixels(pose0, static (r, g, b) => r > 120 && r > b * 2);
        int cyanCount0 = CountPixels(pose0, static (r, g, b) => b > 120 && b > r * 2);
        Assert.True(orangeCount0 > 40, $"Expected orange skinned virtual geometry pixels at pose 0, got {orangeCount0}.");
        Assert.True(cyanCount0 > 40, $"Expected cyan skinned virtual geometry pixels at pose 0, got {cyanCount0}.");
        float orangeCentroidX0 = MeanPixelX(pose0, size, static (r, g, b) => r > 120 && r > b * 2);
        float cyanCentroidX0 = MeanPixelX(pose0, size, static (r, g, b) => b > 120 && b > r * 2);
        Assert.True(orangeCentroidX0 < cyanCentroidX0 - 10f,
            $"Independent DeformationHandles sharing a page pool must separate horizontally ({orangeCentroidX0:F1} vs {cyanCentroidX0:F1}).");

        // Only the fifth (paged) influence moves. Inline skinning alone would leave the centroid unchanged.
        provider.SetPose(handleA, -0.75f, 0f, 0f, resetHistory: false, extraOffset: 2f);
        host.RunFrames(1);
        device.WaitIdle();
        byte[] extraPose = new byte[pose0.Length];
        Assert.True(device.TryReadbackTexture2D(device.GetBackBufferTexture(), extraPose, out _, out _));
        float extraX = MeanPixelX(extraPose, size, static (r, g, b) => r > 120 && r > b * 2);
        Assert.True(extraX > orangeCentroidX0 + 2f, $"Fifth influence did not move the mesh: {orangeCentroidX0} -> {extraX}.");
        Assert.Equal(0, renderer.Draws.VirtualGeometryUploadedBytesLastFrame);

        // Pose 1: advance skeletal pose (preserving previous pose for motion history) with warm paging.
        provider.SetPose(handleA, xOffset: 0.15f, yShear: 0.35f, morphStretch: 0f, resetHistory: false);
        provider.SetPose(handleB, xOffset: 1.05f, yShear: -0.25f, morphStretch: 0f, resetHistory: false);
        host.RunFrames(1);
        Assert.Equal(0, renderer.Draws.VirtualGeometryUploadedBytesLastFrame);
        device.WaitIdle();
        byte[] pose1 = new byte[size * size * 4];
        Assert.True(device.TryReadbackTexture2D(device.GetBackBufferTexture(), pose1, out _, out _));
        SaveCaptureIfRequested(pose1, size, $"virtual-geometry-deform-pose1-{backend}.png");
        float orangeCentroidX1 = MeanPixelX(pose1, size, static (r, g, b) => r > 120 && r > b * 2);
        Assert.True(orangeCentroidX1 > orangeCentroidX0 + 10f,
            $"Skeletal animation must shift rendered pixels right ({orangeCentroidX0:F1} -> {orangeCentroidX1:F1}).");

        // Pose 2: drive morph target strongly (vertical + horizontal expansion) while keeping paging warm.
        provider.SetPose(handleA, xOffset: 0.15f, yShear: 0.35f, morphStretch: 1.0f, resetHistory: false);
        host.RunFrames(1);
        Assert.Equal(0, renderer.Draws.VirtualGeometryUploadedBytesLastFrame);
        device.WaitIdle();
        byte[] pose2 = new byte[size * size * 4];
        Assert.True(device.TryReadbackTexture2D(device.GetBackBufferTexture(), pose2, out _, out _));
        SaveCaptureIfRequested(pose2, size, $"virtual-geometry-deform-morph-{backend}.png");
        int orangeCount1 = CountPixels(pose1, static (r, g, b) => r > 120 && r > b * 2);
        int orangeCount2 = CountPixels(pose2, static (r, g, b) => r > 120 && r > b * 2);
        Assert.True(orangeCount2 > orangeCount1 + 40,
            $"Morph target deformation must expand rendered silhouette ({orangeCount1} -> {orangeCount2} pixels).");
        Assert.InRange(pool.ResidentPageCount, pool.RootPageCount, pool.MaxResidentPages);

        Assert.True(renderer.Scene.SetVirtualGeometryDeformation(instA, default));
        Assert.True(renderer.Scene.RemoveVirtualGeometryInstance(instA));
        Assert.True(renderer.Scene.RemoveVirtualGeometryInstance(instB));

        if (device is VulkanRHIDevice vulkan)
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

    private static float MeanPixelX(byte[] rgba, uint width, Func<int, int, int, bool> match)
    {
        double sumX = 0;
        int count = 0;
        int w = (int)width;
        for (int i = 0, p = 0; i < rgba.Length; i += 4, p++)
        {
            if (match(rgba[i], rgba[i + 1], rgba[i + 2]))
            {
                sumX += p % w;
                count++;
            }
        }
        return count > 0 ? (float)(sumX / count) : -1f;
    }

    private static void SaveCaptureIfRequested(byte[] rgba, uint size, string fileName)
    {
        if (Environment.GetEnvironmentVariable("AIBOU_CREATIVE_CAPTURES") is { Length: > 0 } directory)
        {
            Directory.CreateDirectory(directory);
            new GameTestFrameCapture(size, size, rgba).SavePng(Path.Combine(directory, fileName));
        }
    }

    private static VirtualGeometryMesh CreateDeformableDag()
    {
        const int subdivisions = 10;
        int vertCount = (subdivisions + 1) * (subdivisions + 1);
        var vertices = new AibouVertex[vertCount];
        var indices = new uint[subdivisions * subdivisions * 6];
        var morphExpand = new Vector3[vertCount];
        var skinRanges = new AibouSkinInfluenceRange[vertCount];
        var skinExtras = new List<AibouSkinInfluence>();

        for (int y = 0; y <= subdivisions; y++)
        {
            for (int x = 0; x <= subdivisions; x++)
            {
                int vid = y * (subdivisions + 1) + x;
                float u = (float)x / subdivisions;
                float v = (float)y / subdivisions;
                float px = -0.45f + u * 0.90f;
                float py = -0.45f + v * 0.90f;
                uint extraOffset = (uint)skinExtras.Count;
                skinExtras.Add(new AibouSkinInfluence { BoneIndex = 4, Weight = 0.10f });
                skinRanges[vid] = new AibouSkinInfluenceRange { Offset = extraOffset, Count = 1 };

                float topWeight = v * 0.50f;
                float baseWeight = 0.70f - topWeight;
                vertices[vid] = new AibouVertex
                {
                    Position = new(px, py, 0f),
                    Normal = Vector3.UnitZ,
                    TexCoord = new(u, v),
                    BoneIndex0 = 0,
                    BoneIndex1 = 1,
                    BoneIndex2 = 2,
                    BoneIndex3 = 3,
                    BoneWeights = new Vector4(baseWeight, topWeight, 0.10f, 0.10f),
                    Color = Vector4.One
                };
                morphExpand[vid] = new Vector3(px * 0.85f, py * 0.85f, 0f);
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
            Name = "DeformableVirtualQuad",
            Vertices = vertices,
            Indices = indices,
            Bounds = new BoundingBox(new(-0.45f, -0.45f, 0f), new(0.45f, 0.45f, 0f)),
            SkinInfluences = skinExtras.ToArray(),
            SkinInfluenceRanges = skinRanges,
            MorphTargets = [new AibouMorphTarget { Name = "Expand", PositionDeltas = morphExpand }]
        };
        return ClusterDagBuilder.Build(source);
    }

    private sealed class AnimatedVirtualGeometryDeformationProvider : IDeformationProvider
    {
        private sealed class PoseState
        {
            public readonly Matrix4x4[] CurrentBones = new Matrix4x4[5];
            public readonly Matrix4x4[] PreviousBones = new Matrix4x4[5];
            public readonly float[] CurrentMorphs = new float[1];
            public readonly float[] PreviousMorphs = new float[1];
            public ulong Version;
        }

        private readonly Dictionary<uint, PoseState> _poses = new();

        public void SetPose(DeformationHandle handle, float xOffset, float yShear, float morphStretch, bool resetHistory,
            float extraOffset = 0f)
        {
            if (!_poses.TryGetValue(handle.Value, out PoseState? state))
            {
                state = new PoseState();
                _poses.Add(handle.Value, state);
                resetHistory = true;
            }

            if (!resetHistory)
            {
                Array.Copy(state.CurrentBones, state.PreviousBones, state.CurrentBones.Length);
                Array.Copy(state.CurrentMorphs, state.PreviousMorphs, state.CurrentMorphs.Length);
            }

            Matrix4x4 baseBone = Matrix4x4.CreateTranslation(xOffset, 0f, 0f);
            Matrix4x4 tipBone = Matrix4x4.CreateTranslation(xOffset + yShear, 0.15f * yShear, 0f);
            state.CurrentBones[0] = baseBone;
            state.CurrentBones[1] = tipBone;
            state.CurrentBones[2] = baseBone;
            state.CurrentBones[3] = baseBone;
            state.CurrentBones[4] = tipBone * Matrix4x4.CreateTranslation(extraOffset, 0f, 0f);
            state.CurrentMorphs[0] = morphStretch;

            if (resetHistory)
            {
                Array.Copy(state.CurrentBones, state.PreviousBones, state.CurrentBones.Length);
                Array.Copy(state.CurrentMorphs, state.PreviousMorphs, state.CurrentMorphs.Length);
            }
            state.Version++;
        }

        public bool TryGetDeformation(DeformationHandle handle, out DeformationFrameData data)
        {
            if (!_poses.TryGetValue(handle.Value, out PoseState? state))
            {
                data = default;
                return false;
            }

            data = new DeformationFrameData(
                state.CurrentBones,
                state.PreviousBones,
                state.CurrentMorphs,
                state.PreviousMorphs,
                new BoundingSphere(Vector3.Zero, 4f),
                state.Version);
            return true;
        }
    }
}
