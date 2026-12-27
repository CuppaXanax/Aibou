using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.Rendering;
using Aibou.Rendering.Lighting;
using Aibou.Rhi;
using Aibou.Rhi.D3D12;
using Aibou.UnitTests;
using Xunit;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
[Collection("AllocationGate")]
public sealed class ClusteredLightingE2ETests
{
    private const uint Size = 128;

    private static IAibouHost CreateWarpHost(Action<RendererOptions>? configure = null)
    {
        return AibouHostBuilder.Create()
            .UseD3D12Rhi(o =>
            {
                o.InitialWidth = Size;
                o.InitialHeight = Size;
                o.AdapterPreference = RhiAdapterPreference.Software;
            })
            .AddContentSystem()
            .AddStandard3DRenderer(o =>
            {
                o.Width = Size;
                o.Height = Size;
                o.EnableTemporalJitter = false;
                o.EnableSky = true;
                o.EnableSsao = false;
                o.EnableProbeGi = false;
                o.EnableBloom = false;
                o.EnableFxaa = false;
                configure?.Invoke(o);
            })
            .Build();
    }

    private static byte[] ReadBackbuffer(IAibouHost host, out uint w, out uint h)
    {
        var rhi = host.Services.GetRequiredService<IRhiDevice>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        byte[] rgba = new byte[renderer.Options.Width * renderer.Options.Height * 4];
        Assert.True(rhi.TryReadbackTexture2D(rhi.GetBackBufferTexture(), rgba, out w, out h));
        return rgba;
    }

    private static (byte R, byte G, byte B, byte A) Pixel(byte[] rgba, uint w, int x, int y)
    {
        int idx = (y * (int)w + x) * 4;
        return (rgba[idx], rgba[idx + 1], rgba[idx + 2], rgba[idx + 3]);
    }

    private static float Luma((byte R, byte G, byte B, byte A) p) =>
        0.2126f * p.R + 0.7152f * p.G + 0.0722f * p.B;

    private static CameraState MakeTopDownCamera()
    {
        var cam = new CameraState
        {
            Position = new Vector3(0f, 12f, 0.01f),
            Target = Vector3.Zero,
            Up = -Vector3.UnitZ,
            FovYRadians = MathF.PI / 3f,
            NearPlane = 0.5f,
            FarPlane = 100f,
            ViewportWidth = Size,
            ViewportHeight = Size
        };
        cam.UpdateMatrices(0, enableJitter: false);
        return cam;
    }

    private static (int X, int Y) ProjectWorldToPixel(in CameraState cam, Vector3 worldPos, uint w, uint h)
    {
        Vector4 clip = Vector4.Transform(new Vector4(worldPos, 1f), cam.ViewProjectionMatrix);
        float ndcX = clip.X / clip.W;
        float ndcY = clip.Y / clip.W;
        int px = (int)MathF.Round((ndcX * 0.5f + 0.5f) * (w - 1));
        int py = (int)MathF.Round((0.5f - ndcY * 0.5f) * (h - 1));
        return (Math.Clamp(px, 0, (int)w - 1), Math.Clamp(py, 0, (int)h - 1));
    }

    private static AssetHandle<AibouMaterial> RegisterMatteWhite(ContentManager content) =>
        content.RegisterMaterial(new AibouMaterial
        {
            Name = "MatteWhite",
            Vectors = new(StringComparer.OrdinalIgnoreCase)
            {
                [MaterialParameterNames.BaseColor] = Vector4.One
            },
            Scalars = new(StringComparer.OrdinalIgnoreCase)
            {
                [MaterialParameterNames.Metallic] = 0f,
                [MaterialParameterNames.Roughness] = 0.9f
            }
        });

    [Fact]
    public void ClusteredLighting_64Lights_FourQuadrants_NoCrossTalk()
    {
        using IAibouHost host = CreateWarpHost();
        host.Start();

        var content = host.Services.GetRequiredService<ContentManager>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        renderer.Scene.SunLight = new DirectionalLight { Direction = -Vector3.UnitY, Color = Vector3.Zero, Intensity = 0f, CastsShadows = false };
        renderer.Scene.Sky.IblIntensity = 0f;
        renderer.Scene.Sky.SkyIntensity = 0f;
        renderer.Scene.Camera = MakeTopDownCamera();

        var floorMesh = content.RegisterMesh(LightingTestMeshes.CreatePlane(30f, 30f));
        var mat = RegisterMatteWhite(content);
        renderer.Scene.AddInstance(floorMesh, mat, Matrix4x4.Identity);

        // Place 16 lights per quadrant well isolated by range=1.8 around (+/-4, +/-4)
        Vector2[] centers = [new(-4f, -4f), new(4f, -4f), new(-4f, 4f), new(4f, 4f)];
        Vector3[] colors = [Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, Vector3.One];
        for (int q = 0; q < 4; q++)
        {
            for (int k = 0; k < 16; k++)
            {
                float ox = ((k & 3) - 1.5f) * 0.35f;
                float oz = ((k >> 2) - 1.5f) * 0.35f;
                renderer.Scene.PointLights[renderer.Scene.PointLightCount++] = new PointLight
                {
                    Position = new Vector3(centers[q].X + ox, 0.8f, centers[q].Y + oz),
                    Color = colors[q],
                    Intensity = 4f,
                    Range = 1.8f
                };
            }
        }

        host.RunFrames(2);
        var device = Assert.IsType<D3D12RhiDevice>(host.Services.GetRequiredService<IRhiDevice>());
        Assert.False(((IRhiDevice)device).SupportsAsyncCompute);
        Assert.Equal(0, device.AsyncComputeSubmissionsLastFrame);
        byte[] rgba = ReadBackbuffer(host, out uint w, out uint h);

        var (rx, ry) = ProjectWorldToPixel(in renderer.Scene.Camera, new Vector3(-4f, 0f, -4f), w, h);
        var (gx, gy) = ProjectWorldToPixel(in renderer.Scene.Camera, new Vector3(4f, 0f, -4f), w, h);
        var (bx, by) = ProjectWorldToPixel(in renderer.Scene.Camera, new Vector3(-4f, 0f, 4f), w, h);
        var (wx, wy) = ProjectWorldToPixel(in renderer.Scene.Camera, new Vector3(4f, 0f, 4f), w, h);

        var pRed = Pixel(rgba, w, rx, ry);
        var pGreen = Pixel(rgba, w, gx, gy);
        var pBlue = Pixel(rgba, w, bx, by);
        var pWhite = Pixel(rgba, w, wx, wy);

        Assert.True(pRed.R > 80 && pRed.G <= 2 && pRed.B <= 2, $"Red quadrant pixel unexpected: {pRed}");
        Assert.True(pGreen.G > 80 && pGreen.R <= 2 && pGreen.B <= 2, $"Green quadrant pixel unexpected: {pGreen}");
        Assert.True(pBlue.B > 80 && pBlue.R <= 2 && pBlue.G <= 2, $"Blue quadrant pixel unexpected: {pBlue}");
        Assert.True(pWhite.R > 80 && pWhite.G > 80 && pWhite.B > 80, $"White quadrant pixel unexpected: {pWhite}");
    }

    [Fact]
    public void ClusteredLighting_NativeAdapter_UsesAsyncComputeWithGraphicsJoin()
    {
        using IAibouHost host = AibouHostBuilder.Create()
            .UseD3D12Rhi(o =>
            {
                o.InitialWidth = Size;
                o.InitialHeight = Size;
            })
            .AddContentSystem()
            .AddStandard3DRenderer(o =>
            {
                o.Width = Size;
                o.Height = Size;
                o.EnableTemporalJitter = false;
                o.EnableSky = true;
                o.EnableSsao = false;
                o.EnableProbeGi = false;
                o.EnableBloom = false;
                o.EnableFxaa = false;
                o.EnableClusteredLighting = true;
                o.MaxShadowedSpotLights = 0;
            })
            .Build();

        host.Start();
        var rhi = host.Services.GetRequiredService<IRhiDevice>();
        var device = Assert.IsType<D3D12RhiDevice>(rhi);
        bool supportsAsyncCompute = rhi.SupportsAsyncCompute;
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<ContentManager>();
        renderer.Scene.Camera = MakeTopDownCamera();
        renderer.Scene.SunLight = new DirectionalLight
        {
            Direction = -Vector3.UnitY,
            Color = Vector3.Zero,
            Intensity = 0f,
            CastsShadows = true
        };
        renderer.Scene.Sky.IblIntensity = 0f;
        renderer.Scene.Sky.SkyIntensity = 0f;
        var mesh = content.RegisterMesh(LightingTestMeshes.CreatePlane(30f, 30f));
        var material = RegisterMatteWhite(content);
        renderer.Scene.AddInstance(mesh, material, Matrix4x4.Identity);
        renderer.Scene.PointLights[renderer.Scene.PointLightCount++] = new PointLight
        {
            Position = new Vector3(0f, 1.2f, 0f),
            Color = Vector3.UnitY,
            Intensity = 25f,
            Range = 6f
        };

        host.RunFrames(1);
        device.WaitIdle();
        if (supportsAsyncCompute)
        {
            Assert.True(device.AsyncComputeSubmissionsLastFrame > 0,
                "The standard single-view renderer should submit clustered culling on the native compute queue.");
        }
        else
        {
            Assert.Equal(0, device.AsyncComputeSubmissionsLastFrame);
        }
        Assert.True(renderer.ParallelPassesLastFrame >= 2,
            "The single view should record directional shadow commands on graphics while clustered culling records on compute.");
        Assert.Contains(renderer.LastPassProfiles.ToArray(), pass => pass.PassName == "ClusterLightCullPass");

        byte[] rgba = ReadBackbuffer(host, out uint width, out uint height);
        Assert.Equal((Size, Size), (width, height));
        Assert.True(Pixel(rgba, width, (int)(width / 2), (int)(height / 2)).G > 100,
            "The native async-compute frame should illuminate its nonempty single-view scene.");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ClusteredLighting_LightIndex1023_IlluminatesPlane(bool overflowCluster)
    {
        using IAibouHost host = CreateWarpHost();
        host.Start();

        var content = host.Services.GetRequiredService<ContentManager>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        renderer.Scene.SunLight = new DirectionalLight { Direction = -Vector3.UnitY, Color = Vector3.Zero, Intensity = 0f, CastsShadows = false };
        renderer.Scene.Sky.IblIntensity = 0f;
        renderer.Scene.Sky.SkyIntensity = 0f;
        renderer.Scene.Camera = MakeTopDownCamera();

        var floorMesh = content.RegisterMesh(LightingTestMeshes.CreatePlane(30f, 30f));
        var mat = RegisterMatteWhite(content);
        renderer.Scene.AddInstance(floorMesh, mat, Matrix4x4.Identity);

        // With overflow, even the dark lights intersect the receiver's cluster.
        for (int i = 0; i < 1023; i++)
        {
            renderer.Scene.PointLights[renderer.Scene.PointLightCount++] = new PointLight
            {
                Position = overflowCluster ? new Vector3(0f, 1.2f, 0f) : new Vector3(500f + i, 50f, 500f),
                Color = overflowCluster ? new Vector3(0.001f) : Vector3.UnitX,
                Intensity = 1f,
                Range = overflowCluster ? 6f : 1f
            };
        }

        // Light #1023 directly above the origin
        renderer.Scene.PointLights[renderer.Scene.PointLightCount++] = new PointLight
        {
            Position = new Vector3(0f, 1.2f, 0f),
            Color = Vector3.UnitY,
            Intensity = 25f,
            Range = 6f
        };

        host.RunFrames(2);
        byte[] rgba = ReadBackbuffer(host, out uint w, out uint h);
        var (cx, cy) = ProjectWorldToPixel(in renderer.Scene.Camera, Vector3.Zero, w, h);
        var p = Pixel(rgba, w, cx, cy);

        Assert.True(p.G > 100 && p.G > p.R * 1.5f && p.G > p.B * 1.5f,
            $"Expected bright green illumination from light #1023, got {p}");
    }

    [Fact]
    public void LocalShadowAtlas_ShadowedSpotLight_OccludesReceiverBehindBox()
    {
        byte[] RenderSpotScene(bool castShadows)
        {
            using IAibouHost host = CreateWarpHost(o =>
            {
                o.MaxShadowedSpotLights = 4;
                o.LocalShadowAtlasSize = 1024;
            });
            host.Start();

            var content = host.Services.GetRequiredService<ContentManager>();
            var renderer = host.Services.GetRequiredService<RendererSubsystem>();
            renderer.Scene.SunLight = new DirectionalLight { Direction = -Vector3.UnitY, Color = Vector3.Zero, Intensity = 0f, CastsShadows = false };
            renderer.Scene.Sky.IblIntensity = 0f;
            renderer.Scene.Sky.SkyIntensity = 0f;
            renderer.Scene.Camera = MakeTopDownCamera();

            var floorMesh = content.RegisterMesh(LightingTestMeshes.CreatePlane(30f, 30f));
            var boxMesh = content.RegisterMesh(LightingTestMeshes.CreateBox(1.5f, 1.5f, 1.5f));
            var mat = RegisterMatteWhite(content);

            renderer.Scene.AddInstance(floorMesh, mat, Matrix4x4.Identity);
            // Occluder placed between spot light at (-5, 3, 0) and receiver point at (2.5, 0, 0)
            renderer.Scene.AddInstance(boxMesh, mat, Matrix4x4.CreateTranslation(0f, 1.0f, 0f));

            Vector3 spotPos = new(-5f, 3.0f, 0f);
            Vector3 spotDir = Vector3.Normalize(new Vector3(2.5f, 0f, 0f) - spotPos);
            renderer.Scene.SpotLights[renderer.Scene.SpotLightCount++] = new SpotLight
            {
                Position = spotPos,
                Direction = spotDir,
                Color = Vector3.One,
                Intensity = 60f,
                Range = 20f,
                InnerCosAngle = MathF.Cos(MathF.PI / 6f),
                OuterCosAngle = MathF.Cos(MathF.PI / 4f),
                CastShadows = castShadows,
                ShadowBias = 0.002f
            };

            host.RunFrames(2);
            return ReadBackbuffer(host, out _, out _);
        }

        byte[] unshadowed = RenderSpotScene(castShadows: false);
        byte[] shadowed = RenderSpotScene(castShadows: true);

        CameraState cam = MakeTopDownCamera();
        var (rx, ry) = ProjectWorldToPixel(in cam, new Vector3(2.5f, 0f, 0f), Size, Size);
        float lumaUnshadowed = Luma(Pixel(unshadowed, Size, rx, ry));
        float lumaShadowed = Luma(Pixel(shadowed, Size, rx, ry));

        Assert.True(lumaUnshadowed > 50f, $"Expected lit receiver without shadows, got luma={lumaUnshadowed:F1}");
        Assert.True(lumaShadowed < lumaUnshadowed * 0.35f,
            $"Expected shadowed receiver to be significantly darker: shadowed={lumaShadowed:F1}, unshadowed={lumaUnshadowed:F1}");
    }

    [Fact]
    public void ClusteredLighting_MatchesBruteForceWithinOneBit()
    {
        byte[] RenderWithClusterMode(bool clustered)
        {
            using IAibouHost host = CreateWarpHost(o => o.EnableClusteredLighting = clustered);
            host.Start();

            var content = host.Services.GetRequiredService<ContentManager>();
            var renderer = host.Services.GetRequiredService<RendererSubsystem>();
            renderer.Scene.SunLight = new DirectionalLight { Direction = -Vector3.UnitY, Color = Vector3.Zero, Intensity = 0f, CastsShadows = false };
            renderer.Scene.Camera = MakeTopDownCamera();

            var floorMesh = content.RegisterMesh(LightingTestMeshes.CreatePlane(30f, 30f));
            var mat = RegisterMatteWhite(content);
            renderer.Scene.AddInstance(floorMesh, mat, Matrix4x4.Identity);

            for (int i = 0; i < 24; i++)
            {
                float angle = i * MathF.Tau / 24f;
                renderer.Scene.PointLights[renderer.Scene.PointLightCount++] = new PointLight
                {
                    Position = new Vector3(MathF.Cos(angle) * 4f, 1.0f, MathF.Sin(angle) * 4f),
                    Color = new Vector3((i % 3 == 0) ? 1f : 0.2f, (i % 3 == 1) ? 1f : 0.2f, (i % 3 == 2) ? 1f : 0.2f),
                    Intensity = 6f,
                    Range = 3.5f
                };
            }

            renderer.Scene.SpotLights[renderer.Scene.SpotLightCount++] = new SpotLight
            {
                Position = new Vector3(0f, 4f, 0f),
                Direction = -Vector3.UnitY,
                Color = new Vector3(1f, 0.9f, 0.7f),
                Intensity = 18f,
                Range = 10f,
                InnerCosAngle = 0.85f,
                OuterCosAngle = 0.65f,
                CastShadows = false
            };

            host.RunFrames(2);
            return ReadBackbuffer(host, out _, out _);
        }

        byte[] clusteredImg = RenderWithClusterMode(clustered: true);
        byte[] bruteForceImg = RenderWithClusterMode(clustered: false);

        int maxDiff = 0;
        for (int i = 0; i < clusteredImg.Length; i++)
        {
            int diff = Math.Abs(clusteredImg[i] - bruteForceImg[i]);
            if (diff > maxDiff)
            {
                maxDiff = diff;
            }
        }

        Assert.True(maxDiff <= 1, $"Clustered vs brute-force max channel diff was {maxDiff}/255 (expected <= 1).");
    }

    [Theory]
    [InlineData(128)]
    [InlineData(129)]
    public void ClusteredLighting_PackedIndexBoundary128And129_AllRemainVisible(int lightCount)
    {
        using IAibouHost host = CreateWarpHost();
        host.Start();

        var content = host.Services.GetRequiredService<ContentManager>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        renderer.Scene.SunLight = new DirectionalLight { Direction = -Vector3.UnitY, Color = Vector3.Zero, Intensity = 0f, CastsShadows = false };
        renderer.Scene.Sky.IblIntensity = 0f;
        renderer.Scene.Sky.SkyIntensity = 0f;
        renderer.Scene.Camera = MakeTopDownCamera();

        var floorMesh = content.RegisterMesh(LightingTestMeshes.CreatePlane(30f, 30f));
        var mat = RegisterMatteWhite(content);
        renderer.Scene.AddInstance(floorMesh, mat, Matrix4x4.Identity);

        for (int i = 0; i < lightCount; i++)
        {
            bool final = i == lightCount - 1;
            renderer.Scene.PointLights[renderer.Scene.PointLightCount++] = new PointLight
            {
                Position = new Vector3(0f, 1.2f, 0f),
                Color = final ? Vector3.UnitY : Vector3.UnitX,
                Intensity = final ? 25f : 1f,
                Range = 6f
            };
        }

        host.RunFrames(2);
        byte[] rgba = ReadBackbuffer(host, out uint w, out uint h);
        var (cx, cy) = ProjectWorldToPixel(in renderer.Scene.Camera, Vector3.Zero, w, h);
        var p = Pixel(rgba, w, cx, cy);
        Assert.True(p.R > 20 && p.G > 100 && p.B <= 2,
            $"Expected nonzero red contribution from the preceding list and green from index {lightCount - 1}, got {p}");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ClusteredLighting_1024DenseNonzeroLights_MatchesBruteForceWithinOneBit(bool toon)
    {
        byte[] RenderWithClusterMode(bool clustered)
        {
            using IAibouHost host = CreateWarpHost(o => o.EnableClusteredLighting = clustered);
            host.Start();

            var content = host.Services.GetRequiredService<ContentManager>();
            var renderer = host.Services.GetRequiredService<RendererSubsystem>();
            renderer.Scene.SunLight = new DirectionalLight { Direction = -Vector3.UnitY, Color = Vector3.Zero, Intensity = 0f, CastsShadows = false };
            renderer.Scene.Sky.IblIntensity = 0f;
            renderer.Scene.Sky.SkyIntensity = 0f;
            renderer.Scene.Camera = MakeTopDownCamera();

            var floorMesh = content.RegisterMesh(LightingTestMeshes.CreatePlane(30f, 30f));
            var material = toon
                ? new AibouMaterial
                {
                    Name = "DenseOverflowMToon",
                    ShaderTemplate = "Aibou/MToon",
                    ShadingModel = MaterialShadingModel.MToon,
                    Vectors = new(StringComparer.OrdinalIgnoreCase)
                    {
                        [MaterialParameterNames.BaseColor] = Vector4.One,
                        [MaterialParameterNames.ShadeColor] = Vector4.Zero
                    },
                    Scalars = new(StringComparer.OrdinalIgnoreCase)
                    {
                        [MaterialParameterNames.ShadeShift] = 0f,
                        [MaterialParameterNames.Toony] = 0.8f
                    }
                }
                : new AibouMaterial
                {
                    Name = "DenseOverflowPbr",
                    Vectors = new(StringComparer.OrdinalIgnoreCase)
                    {
                        [MaterialParameterNames.BaseColor] = Vector4.One
                    },
                    Scalars = new(StringComparer.OrdinalIgnoreCase)
                    {
                        [MaterialParameterNames.Metallic] = 0f,
                        [MaterialParameterNames.Roughness] = 0.9f
                    }
                };
            var mat = content.RegisterMaterial(material);
            if (toon)
            {
                renderer.Materials!.Resolve(mat, material).ToonLocalLights = true;
            }
            renderer.Scene.AddInstance(floorMesh, mat, Matrix4x4.Identity);

            for (int i = 0; i < RenderScene.MaxLocalLights; i++)
            {
                float r = 0.2f + 0.05f * (i % 5);
                float g = 0.2f + 0.05f * ((i + 2) % 5);
                float b = 0.2f + 0.05f * ((i + 4) % 5);
                renderer.Scene.PointLights[renderer.Scene.PointLightCount++] = new PointLight
                {
                    Position = new Vector3(((i % 9) - 4) * 0.08f, 1.2f, (((i / 9) % 9) - 4) * 0.08f),
                    // The unmasked receiver accepts either mask. Force the reference through
                    // full evaluation and exercise the clustered prefix-to-general transition.
                    LightLinkMask = clustered && i < RenderScene.MaxLocalLights - 1 ? (ushort)0 : (ushort)1,
                    Color = new Vector3(r, g, b),
                    Intensity = 0.05f,
                    Range = 6f
                };
            }

            host.RunFrames(2);
            return ReadBackbuffer(host, out _, out _);
        }

        byte[] clusteredImg = RenderWithClusterMode(clustered: true);
        byte[] bruteForceImg = RenderWithClusterMode(clustered: false);
        CameraState camera = MakeTopDownCamera();
        var (cx, cy) = ProjectWorldToPixel(in camera, Vector3.Zero, Size, Size);
        var clusteredPixel = Pixel(clusteredImg, Size, cx, cy);
        var referencePixel = Pixel(bruteForceImg, Size, cx, cy);
        Assert.True(Luma(clusteredPixel) > 10f && Luma(referencePixel) > 10f,
            $"Expected nonblack {(toon ? "MToon" : "PBR")} contributions from all 1024 lights; clustered={clusteredPixel}, reference={referencePixel}.");

        int maxDiff = 0;
        for (int i = 0; i < clusteredImg.Length; i++)
        {
            int diff = Math.Abs(clusteredImg[i] - bruteForceImg[i]);
            if (diff > maxDiff)
            {
                maxDiff = diff;
            }
        }

        Assert.True(maxDiff <= 1,
            $"Clustered {(toon ? "MToon" : "PBR")} 1024-light mask vs brute-force max channel diff was {maxDiff}/255 (expected <= 1).");
    }

    [Fact]
    public void ClusteredLighting_1024Lights_4ShadowedSpots_ZeroSteadyStateAllocations()
    {
        using IAibouHost host = CreateWarpHost(o =>
        {
            o.EnableClusteredLighting = true;
            o.MaxShadowedSpotLights = 4;
            o.LocalShadowAtlasSize = 512;
        });
        host.Start();

        var content = host.Services.GetRequiredService<ContentManager>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        renderer.Scene.Camera = MakeTopDownCamera();

        var floorMesh = content.RegisterMesh(LightingTestMeshes.CreatePlane(30f, 30f));
        var boxMesh = content.RegisterMesh(LightingTestMeshes.CreateBox(1f, 1f, 1f));
        var mat = RegisterMatteWhite(content);
        renderer.Scene.AddInstance(floorMesh, mat, Matrix4x4.Identity);
        renderer.Scene.AddInstance(boxMesh, mat, Matrix4x4.CreateTranslation(0f, 0.5f, 0f));

        // 1020 point lights + 4 shadowed spot lights = 1024 local lights
        for (int i = 0; i < 1020; i++)
        {
            float x = ((i % 32) - 16) * 0.5f;
            float z = ((i / 32) - 16) * 0.5f;
            renderer.Scene.PointLights[renderer.Scene.PointLightCount++] = new PointLight
            {
                Position = new Vector3(x, 1.0f, z),
                Color = Vector3.One,
                Intensity = 0.5f,
                Range = 1.5f
            };
        }

        for (int s = 0; s < 4; s++)
        {
            float a = s * MathF.PI * 0.5f;
            Vector3 pos = new(MathF.Cos(a) * 4f, 3f, MathF.Sin(a) * 4f);
            renderer.Scene.SpotLights[renderer.Scene.SpotLightCount++] = new SpotLight
            {
                Position = pos,
                Direction = Vector3.Normalize(-pos),
                Color = Vector3.One,
                Intensity = 10f,
                Range = 12f,
                InnerCosAngle = 0.9f,
                OuterCosAngle = 0.7f,
                CastShadows = true
            };
        }

        // Warmup
        host.RunFrames(5);

        long before = GC.GetAllocatedBytesForCurrentThread();
        host.RunFrames(60);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(0L, allocated);
    }

    [Fact]
    public void DefaultD3D12Renderer_RecordsIndependentRealPassesConcurrentlyInSingleView()
    {
        using IAibouHost host = CreateWarpHost(o =>
        {
            o.EnableClusteredLighting = true;
            o.MaxShadowedSpotLights = 0;
        });
        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<ContentManager>();
        var device = Assert.IsType<D3D12RhiDevice>(host.Services.GetRequiredService<IRhiDevice>());
        renderer.Scene.Camera = MakeTopDownCamera();
        renderer.Scene.SunLight = new DirectionalLight
        {
            Direction = -Vector3.UnitY,
            Color = Vector3.Zero,
            Intensity = 0f,
            CastsShadows = true
        };
        renderer.Scene.Sky.IblIntensity = 0f;
        renderer.Scene.Sky.SkyIntensity = 0f;
        var mesh = content.RegisterMesh(LightingTestMeshes.CreatePlane(30f, 30f));
        var material = RegisterMatteWhite(content);
        renderer.Scene.AddInstance(mesh, material, Matrix4x4.Identity);
        renderer.Scene.PointLights[renderer.Scene.PointLightCount++] = new PointLight
        {
            Position = new Vector3(0f, 1.2f, 0f),
            Color = Vector3.UnitY,
            Intensity = 25f,
            Range = 6f
        };

        host.RunFrames(device.FrameLatency + 2);

        Assert.True(renderer.ParallelPassesLastFrame >= 2,
            $"The single-view standard renderer should record independent cluster-cull and directional-shadow passes concurrently. Registered passes: {string.Join(", ", renderer.RenderGraphPasses.Select(pass => pass.Name))}");
        Assert.True(device.LastGpuFrameTimeMs > 0,
            "D3D12 frame timestamps must span the multiple graphics command lists recorded by the default renderer.");
        byte[] rgba = ReadBackbuffer(host, out uint width, out uint height);
        Assert.True(Pixel(rgba, width, (int)(width / 2), (int)(height / 2)).G > 100,
            "The single-view default renderer should illuminate its nonempty scene.");
    }

    [Fact]
    public void DefaultD3D12Renderer_RecordsIndependentShadowAndViewClearPassesConcurrently()
    {
        using IAibouHost host = CreateWarpHost(o =>
        {
            o.EnableClusteredLighting = false;
            o.MaxShadowedSpotLights = 0;
        });
        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        renderer.Scene.Camera = MakeTopDownCamera();
        renderer.Scene.SunLight.CastsShadows = false;
        renderer.ScreenViews.Add(renderer.Scene.Camera, new System.Drawing.RectangleF(0f, 0f, 0.5f, 1f));
        renderer.ScreenViews.Add(renderer.Scene.Camera, new System.Drawing.RectangleF(0.5f, 0f, 0.5f, 1f));

        host.RunFrames(2);

        Assert.True(renderer.ParallelPassesLastFrame >= 2,
            $"The standard split-view renderer should record its independent view clear and shadow passes concurrently. Registered passes: {string.Join(", ", renderer.RenderGraphPasses.Select(pass => pass.Name))}");
    }

    [Fact]
    public void ClusteredLighting_FarPlane1000_LightAtZ400_IlluminatesCleanly()
    {
        using IAibouHost host = CreateWarpHost(o =>
        {
            o.EnableClusteredLighting = true;
            o.ClusterMaxDistance = 200f;
            o.MaxShadowedSpotLights = 0;
        });
        host.Start();

        var content = host.Services.GetRequiredService<ContentManager>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        renderer.Scene.SunLight = new DirectionalLight { Direction = -Vector3.UnitY, Color = Vector3.Zero, Intensity = 0f, CastsShadows = false };
        renderer.Scene.Sky.IblIntensity = 0f;
        renderer.Scene.Sky.SkyIntensity = 0f;

        var cam = new CameraState
        {
            Position = Vector3.Zero,
            Target = new Vector3(0f, 0f, 402f),
            Up = Vector3.UnitY,
            FovYRadians = MathF.PI / 3f,
            NearPlane = 0.5f,
            FarPlane = 1000f,
            ViewportWidth = Size,
            ViewportHeight = Size
        };
        cam.UpdateMatrices(0, enableJitter: false);
        renderer.Scene.Camera = cam;

        // Wall whose front face sits at z = 402 facing the camera at z = 0
        var wallMesh = content.RegisterMesh(LightingTestMeshes.CreateBox(300f, 300f, 20f));
        var mat = RegisterMatteWhite(content);
        renderer.Scene.AddInstance(wallMesh, mat, Matrix4x4.CreateTranslation(0f, 0f, 412f));

        // Point light at z = 400 (well beyond ClusterMaxDistance = 200, inside FarPlane = 1000)
        renderer.Scene.PointLights[renderer.Scene.PointLightCount++] = new PointLight
        {
            Position = new Vector3(0f, 0f, 400f),
            Color = Vector3.UnitY,
            Intensity = 40f,
            Range = 15f
        };

        host.RunFrames(2);
        byte[] rgba = ReadBackbuffer(host, out uint w, out uint h);
        var (cx, cy) = ProjectWorldToPixel(in renderer.Scene.Camera, new Vector3(0f, 0f, 402f), w, h);
        var p = Pixel(rgba, w, cx, cy);

        Assert.True(p.G > 100 && p.R <= 2 && p.B <= 2,
            $"Expected bright green illumination at z=400 beyond ClusterMaxDistance, got {p}");
    }

    [Fact]
    public void LocalShadowAtlas_ThinOccluder30cmAboveReceiver_At70PercentRange_NoPeterPanning()
    {
        static CameraState MakeContactShadowCamera()
        {
            var cam = new CameraState
            {
                Position = new Vector3(2.5f, 5.0f, 0.01f),
                Target = Vector3.Zero,
                Up = Vector3.UnitY,
                FovYRadians = MathF.PI / 3f,
                NearPlane = 0.5f,
                FarPlane = 100f,
                ViewportWidth = Size,
                ViewportHeight = Size
            };
            cam.UpdateMatrices(0, enableJitter: false);
            return cam;
        }

        byte[] RenderContactScene(bool castShadows)
        {
            using IAibouHost host = CreateWarpHost(o =>
            {
                o.MaxShadowedSpotLights = 4;
                o.LocalShadowAtlasSize = 1024;
            });
            host.Start();

            var content = host.Services.GetRequiredService<ContentManager>();
            var renderer = host.Services.GetRequiredService<RendererSubsystem>();
            renderer.Scene.SunLight = new DirectionalLight { Direction = -Vector3.UnitY, Color = Vector3.Zero, Intensity = 0f, CastsShadows = false };
            renderer.Scene.Sky.IblIntensity = 0f;
            renderer.Scene.Sky.SkyIntensity = 0f;
            renderer.Scene.Camera = MakeContactShadowCamera();

            var floorMesh = content.RegisterMesh(LightingTestMeshes.CreatePlane(30f, 30f));
            var occluderMesh = content.RegisterMesh(LightingTestMeshes.CreateBox(0.6f, 0.05f, 2.0f));
            var mat = RegisterMatteWhite(content);

            renderer.Scene.AddInstance(floorMesh, mat, Matrix4x4.Identity);
            // Thin occluder whose bottom face is 0.30 m above the receiver floor, blocking the light ray to (0, 0, 0)
            renderer.Scene.AddInstance(occluderMesh, mat, Matrix4x4.CreateTranslation(-0.35f, 0.325f, 0f));

            // Spot light 14.0 m from (0, 0, 0) = 70% of Range = 20 m
            Vector3 spotPos = new(-9.9f, 9.9f, 0f);
            Vector3 spotDir = Vector3.Normalize(Vector3.Zero - spotPos);
            renderer.Scene.SpotLights[renderer.Scene.SpotLightCount++] = new SpotLight
            {
                Position = spotPos,
                Direction = spotDir,
                Color = Vector3.One,
                Intensity = 600f,
                Range = 20f,
                InnerCosAngle = MathF.Cos(MathF.PI / 6f),
                OuterCosAngle = MathF.Cos(MathF.PI / 4f),
                CastShadows = castShadows,
                ShadowBias = 0f
            };

            host.RunFrames(2);
            return ReadBackbuffer(host, out _, out _);
        }

        byte[] unshadowed = RenderContactScene(castShadows: false);
        byte[] shadowed = RenderContactScene(castShadows: true);

        CameraState cam = MakeContactShadowCamera();
        var (rx, ry) = ProjectWorldToPixel(in cam, Vector3.Zero, Size, Size);
        float lumaUnshadowed = Luma(Pixel(unshadowed, Size, rx, ry));
        float lumaShadowed = Luma(Pixel(shadowed, Size, rx, ry));

        Assert.True(lumaUnshadowed > 50f, $"Expected lit receiver without shadows, got luma={lumaUnshadowed:F1}");
        Assert.True(lumaShadowed < lumaUnshadowed * 0.35f,
            $"Expected crisp contact shadow with zero peter-panning: shadowed={lumaShadowed:F1}, unshadowed={lumaUnshadowed:F1}");
    }
}
