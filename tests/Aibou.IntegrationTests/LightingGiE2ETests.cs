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
public sealed class LightingGiE2ETests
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

    private static float RowMeanLuma(byte[] rgba, uint w, int y)
    {
        double sum = 0.0;
        for (int x = 0; x < (int)w; x++)
        {
            sum += Luma(Pixel(rgba, w, x, y));
        }
        return (float)(sum / w);
    }

    private static CameraState MakeCamera(
        Vector3 position,
        Vector3 target,
        float fovY = MathF.PI / 3f,
        float near = 0.1f,
        float far = 100f,
        uint width = Size,
        uint height = Size)
    {
        var cam = new CameraState
        {
            Position = position,
            Target = target,
            Up = Vector3.UnitY,
            FovYRadians = fovY,
            NearPlane = near,
            FarPlane = far,
            ViewportWidth = width,
            ViewportHeight = height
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

    [Fact]
    public void OutlinePass_BindsSmoothedNormalsAndAllFourSceneTargets()
    {
        using IAibouHost host = CreateWarpHost(o =>
        {
            o.EnableSky = false;
            o.EnableSsao = false;
            o.EnableProbeGi = false;
        });
        host.Start();
        var content = host.Services.GetRequiredService<ContentManager>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        AibouMesh box = LightingTestMeshes.CreateBox(1f, 1f, 1f);
        Vector3[] smoothedNormals = GeometryPreprocessor.ComputeSmoothedNormals(box);
        for (int i = 0; i < box.Vertices.Length; i++)
        {
            Assert.True(Vector3.Distance(Vector3.Normalize(box.Vertices[i].Position), smoothedNormals[i]) < 1e-5f);
        }

        var mesh = content.RegisterMesh(box);
        var material = new AibouMaterial { Name = "InkBox", Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = Vector4.One } };
        var handle = content.RegisterMaterial(material);
        renderer.Scene.Camera = MakeCamera(new Vector3(0f, 1.5f, 4f), Vector3.Zero);
        renderer.Scene.AddInstance(mesh, handle, Matrix4x4.Identity);
        var ink = renderer.Materials!.Resolve(handle, material);
        ink.OutlineWidth = 0.06f;

        host.RunFrames(2);

        Assert.True(renderer.DrawCallsLastFrame >= 2);
        Assert.Contains(renderer.RenderGraphPasses, pass => pass.Name == "OutlinePass");
        Assert.Equal(0, renderer.DrawsDroppedLastFrame);
    }

    // T1: Empty scene renders Preetham sky gradient
    [Fact]
    public void Sky_EmptyScene_RendersPreethamGradient()
    {
        using IAibouHost host = CreateWarpHost(o =>
        {
            o.EnableSky = true;
            o.EnableSsao = false;
            o.EnableProbeGi = false;
        });
        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        // Camera pitched upward ~29 deg (FOV 60 deg) so row 120 is just above the horizon and row 8 is high blue sky
        renderer.Scene.Camera = MakeCamera(
            new Vector3(0f, 1.5f, 0f),
            new Vector3(0f, 7.0f, -10f),
            far: 200f);

        host.RunFrames(2);
        byte[] rgba = ReadBackbuffer(host, out uint w, out uint h);

        var topCenter = Pixel(rgba, w, (int)w / 2, 8);
        Assert.True(topCenter.B > topCenter.R + 25, $"Expected sky zenith B > R + 25, got RGB=({topCenter.R},{topCenter.G},{topCenter.B})");

        float horizonLuma = RowMeanLuma(rgba, w, 120);
        float zenithLuma = RowMeanLuma(rgba, w, 8);
        Assert.True(horizonLuma > zenithLuma, $"Expected horizon luma ({horizonLuma:F1}) > zenith luma ({zenithLuma:F1}).");

        // Zero sun intensity -> near-black sky
        renderer.Scene.SunLight.Intensity = 0f;
        host.RunFrames(2);
        byte[] dark = ReadBackbuffer(host, out w, out h);
        for (int i = 0; i < dark.Length; i += 4)
        {
            Assert.True(dark[i] <= 6 && dark[i + 1] <= 6 && dark[i + 2] <= 6,
                $"Expected channel <= 6 when SunLight.Intensity=0, got ({dark[i]},{dark[i + 1]},{dark[i + 2]}) at pixel {i / 4}.");
        }
    }

    // T2: CSM box casts shadow on ground
    [Fact]
    public void Csm_BoxCastsShadowOnGround()
    {
        using IAibouHost host = CreateWarpHost(o =>
        {
            o.EnableSky = true;
            o.EnableSsao = false;
            o.EnableProbeGi = false;
        });
        host.Start();
        var content = host.Services.GetRequiredService<ContentManager>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();

        renderer.Scene.SunLight = new DirectionalLight
        {
            Direction = Vector3.Normalize(new Vector3(0.2f, -1f, 0.1f)),
            Color = new Vector3(1f, 1f, 1f),
            Intensity = 3.0f,
            CastsShadows = true
        };
        renderer.Scene.Sky.SkyIntensity = 0f;
        renderer.Scene.Sky.IblIntensity = 0f;
        renderer.Scene.Camera = MakeCamera(new Vector3(0f, 6f, 6f), Vector3.Zero);

        var planeMesh = content.RegisterMesh(LightingTestMeshes.CreatePlane(20f, 20f));
        var boxMesh = content.RegisterMesh(LightingTestMeshes.CreateBox(1f, 1f, 1f));
        var mat = content.RegisterMaterial(new AibouMaterial
        { Name = "WhiteMatte", Scalars = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.Roughness] = 0.9f, [MaterialParameterNames.Metallic] = 0f }, Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = new Vector4(0.8f, 0.8f, 0.8f, 1f) } });

        renderer.Scene.AddInstance(planeMesh, mat, Matrix4x4.Identity);
        renderer.Scene.AddInstance(boxMesh, mat, Matrix4x4.CreateTranslation(0f, 1.5f, 0f));

        host.RunFrames(3);
        byte[] rgba = ReadBackbuffer(host, out uint w, out uint h);

        // Projected shadow center of (0, 1.5, 0) along sun (0.2, -1, 0.1) onto y=0 is (0.3, 0, 0.15)
        var (sx, sy) = ProjectWorldToPixel(renderer.Scene.Camera, new Vector3(0.3f, 0f, 0.15f), w, h);
        var (lx, ly) = ProjectWorldToPixel(renderer.Scene.Camera, new Vector3(0f, 0f, 4f), w, h);

        float shadowLuma = Luma(Pixel(rgba, w, sx, sy));
        float litLuma = Luma(Pixel(rgba, w, lx, ly));
        Assert.True(litLuma > 30f, $"Expected lit ground pixel > 30, got {litLuma:F1}");
        Assert.True(shadowLuma <= 0.5f * litLuma,
            $"Expected shadow luma ({shadowLuma:F1}) <= 0.5 * lit luma ({litLuma:F1}).");

        // Disable shadow casting on the sun (CastsShadows = false, flag bit0 = 0)
        renderer.Scene.SunLight.CastsShadows = false;

        host.RunFrames(3);
        byte[] noShadow = ReadBackbuffer(host, out w, out h);
        float unshadowedLuma = Luma(Pixel(noShadow, w, sx, sy));
        float litLuma2 = Luma(Pixel(noShadow, w, lx, ly));
        Assert.True(unshadowedLuma >= 0.95f * litLuma2,
            $"Expected CastsShadows=false ratio >= 0.95, got {unshadowedLuma:F1} / {litLuma2:F1}.");
    }

    // T3: Cascade debug shows 4 cascades monotonically from bottom to top
    [Fact]
    public void Csm_CascadeDebug_FourCascadesMonotonic()
    {
        using IAibouHost host = CreateWarpHost(o =>
        {
            o.ShadowDistance = 50f;
            o.DebugView = LightingDebugView.ShadowCascades;
        });
        host.Start();
        var content = host.Services.GetRequiredService<ContentManager>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();

        renderer.Scene.Camera = MakeCamera(
            new Vector3(0f, 2f, 0f),
            new Vector3(0f, 0f, -30f),
            near: 0.2f, far: 150f);

        var planeMesh = content.RegisterMesh(LightingTestMeshes.CreatePlane(200f, 200f));
        var mat = content.RegisterMaterial(new AibouMaterial { Name = "White", Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = Vector4.One } });
        renderer.Scene.AddInstance(planeMesh, mat, Matrix4x4.CreateTranslation(0f, 0f, -60f));

        host.RunFrames(2);
        byte[] rgba = ReadBackbuffer(host, out uint w, out uint h);

        int cx = (int)w / 2;
        int prevCascade = -1;
        bool[] seen = new bool[4];

        for (int y = (int)h - 1; y >= 0; y--)
        {
            var p = Pixel(rgba, w, cx, y);
            int c = ClassifyCascadeColor(p);
            if (c < 0)
            {
                continue;
            }

            if (prevCascade >= 0)
            {
                Assert.True(c >= prevCascade, $"Cascade index decreased at y={y}: {prevCascade} -> {c} (RGB={p.R},{p.G},{p.B}).");
            }
            prevCascade = c;
            seen[c] = true;
        }

        Assert.True(seen[0] && seen[1] && seen[2] && seen[3],
            $"Expected all 4 cascades visible, got [{seen[0]}, {seen[1]}, {seen[2]}, {seen[3]}].");
    }

    private static int ClassifyCascadeColor((byte R, byte G, byte B, byte A) p)
    {
        if (p.R > 210 && p.G > 210 && p.B > 210)
        {
            return 3; // white (1.0, 1.0, 1.0)
        }

        if (p.R > 200 && p.G < 150 && p.B < 150)
        {
            return 0; // red   (1.0, 0.15, 0.15)
        }

        if (p.G > 200 && p.R < 150 && p.B < 150)
        {
            return 1; // green (0.15, 1.0, 0.15)
        }

        if (p.B > 200 && p.R < 150 && p.B > p.G + 30)
        {
            return 2; // blue  (0.15, 0.45, 1.0)
        }

        return -1;
    }

    // T4: Static camera is byte-identical across frames 9 and 10
    [Fact]
    public void Csm_StaticCamera_DeterministicAcrossFrames()
    {
        using IAibouHost host = CreateWarpHost(o =>
        {
            o.EnableSky = true;
            o.EnableSsao = false;
            o.EnableProbeGi = false;
        });
        host.Start();
        var content = host.Services.GetRequiredService<ContentManager>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();

        renderer.Scene.Camera = MakeCamera(new Vector3(0f, 6f, 6f), Vector3.Zero);

        var plane = content.RegisterMesh(LightingTestMeshes.CreatePlane(20f, 20f));
        var box = content.RegisterMesh(LightingTestMeshes.CreateBox(1f, 1f, 1f));
        var mat = content.RegisterMaterial(new AibouMaterial { Name = "Mat", Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = Vector4.One } });
        renderer.Scene.AddInstance(plane, mat, Matrix4x4.Identity);
        renderer.Scene.AddInstance(box, mat, Matrix4x4.CreateTranslation(0f, 1.5f, 0f));

        host.RunFrames(9);
        byte[] frame9 = ReadBackbuffer(host, out _, out _);
        host.RunFrames(1);
        byte[] frame10 = ReadBackbuffer(host, out _, out _);

        Assert.Equal(frame9, frame10);
    }

    // T5: GTAO darkens corner crease
    [Fact]
    public void Ao_CornerCreaseDarkens()
    {
        using IAibouHost host = CreateWarpHost(o =>
        {
            o.EnableSsao = true;
            o.EnableSky = true;
            o.DebugView = LightingDebugView.AmbientOcclusion;
        });
        host.Start();
        var content = host.Services.GetRequiredService<ContentManager>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();

        // Camera looking toward the floor+wall corner at x=0, y=0
        renderer.Scene.Camera = MakeCamera(
            new Vector3(-3.5f, 2.5f, 4f),
            new Vector3(-0.5f, 0.5f, 0f),
            far: 50f);

        var floor = content.RegisterMesh(LightingTestMeshes.CreatePlane(16f, 16f, name: "Floor"));
        var wall = content.RegisterMesh(LightingTestMeshes.CreateBox(0.2f, 6f, 16f, name: "Wall"));
        var mat = content.RegisterMaterial(new AibouMaterial { Name = "White", Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = Vector4.One } });

        renderer.Scene.AddInstance(floor, mat, Matrix4x4.CreateTranslation(-4f, 0f, 0f));
        renderer.Scene.AddInstance(wall, mat, Matrix4x4.CreateTranslation(0.1f, 3f, 0f));

        host.RunFrames(3);
        byte[] rgba = ReadBackbuffer(host, out uint w, out uint h);

        var (creaseX, creaseY) = ProjectWorldToPixel(renderer.Scene.Camera, new Vector3(0f, 0f, 0f), w, h);
        var (openX, openY) = ProjectWorldToPixel(renderer.Scene.Camera, new Vector3(-3.0f, 0f, 0f), w, h);

        // Sample 2 px to the left of the crease (on the floor side)
        int nearCreaseX = Math.Clamp(creaseX - 2, 0, (int)w - 1);
        byte creaseAo = Pixel(rgba, w, nearCreaseX, creaseY).R;
        byte openAo = Pixel(rgba, w, openX, openY).R;
        byte skyAo = Pixel(rgba, w, 4, 4).R;

        Assert.True(openAo >= 230, $"Expected open-floor AO >= 230, got {openAo}.");
        Assert.True(creaseAo < 0.75f * openAo, $"Expected crease AO ({creaseAo}) < 0.75 * open AO ({openAo}).");
        Assert.Equal(255, skyAo);
    }

    // T6: Smooth metallic floor reflects blue sky via IBL
    [Fact]
    public void Ibl_SmoothMetalFloor_ReflectsSky()
    {
        static (byte R, byte G, byte B, byte A) RenderFloorWithRoughness(float roughness)
        {
            using IAibouHost host = CreateWarpHost(o =>
            {
                o.EnableSky = true;
                o.EnableSsao = false;
                o.EnableProbeGi = false;
            });
            host.Start();
            var content = host.Services.GetRequiredService<ContentManager>();
            var renderer = host.Services.GetRequiredService<RendererSubsystem>();

            // Sun behind camera (+Z), camera looking toward -Z at grazing angle onto floor
            renderer.Scene.SunLight = new DirectionalLight
            {
                Direction = Vector3.Normalize(new Vector3(0f, -0.7f, -0.7f)),
                Color = Vector3.One,
                Intensity = 3.0f,
                CastsShadows = false
            };
            renderer.Scene.Sky.SkyIntensity = 1.0f;
            renderer.Scene.Sky.IblIntensity = 1.0f;
            renderer.Scene.Camera = MakeCamera(
                new Vector3(0f, 0.8f, 4f),
                new Vector3(0f, 0.2f, -4f));

            var floor = content.RegisterMesh(LightingTestMeshes.CreatePlane(40f, 40f));
            var metal = content.RegisterMaterial(new AibouMaterial
            { Name = "Metal", Scalars = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.Metallic] = 1.0f, [MaterialParameterNames.Roughness] = roughness }, Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = new Vector4(0.95f, 0.95f, 0.95f, 1f) } });
            renderer.Scene.AddInstance(floor, metal, Matrix4x4.Identity);

            host.RunFrames(3);
            byte[] rgba = ReadBackbuffer(host, out uint w, out uint h);
            return Pixel(rgba, w, (int)w / 2, (int)(h * 3 / 4));
        }

        var smooth = RenderFloorWithRoughness(0.1f);
        var rough = RenderFloorWithRoughness(0.9f);

        Assert.True(smooth.B > smooth.R + 15,
            $"Expected smooth metal floor B > R + 15, got RGB=({smooth.R},{smooth.G},{smooth.B}).");
        Assert.True(Luma(smooth) > Luma(rough),
            $"Expected smooth metal luma ({Luma(smooth):F1}) > rough metal luma ({Luma(rough):F1}).");
    }

    // T7: Up-facing diffuse quad is brighter than down-facing quad under sky SH9
    [Fact]
    public void Ibl_UpFacingBrighterThanDownFacing()
    {
        using IAibouHost host = CreateWarpHost(o =>
        {
            o.EnableSky = true;
            o.EnableSsao = false;
            o.EnableProbeGi = false;
            o.DebugView = LightingDebugView.IndirectOnly;
        });
        host.Start();
        var content = host.Services.GetRequiredService<ContentManager>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();

        renderer.Scene.Sky.SkyIntensity = 1.0f;
        renderer.Scene.Sky.IblIntensity = 1.0f;
        renderer.Scene.Camera = MakeCamera(new Vector3(0f, 0f, 5f), Vector3.Zero, far: 50f);

        // Two quads: left facing +Y (tilted slightly toward camera), right facing -Y (tilted slightly toward camera)
        var upMesh = content.RegisterMesh(LightingTestMeshes.CreatePlane(2f, 2f, facingDown: false, name: "UpQuad"));
        var downMesh = content.RegisterMesh(LightingTestMeshes.CreatePlane(2f, 2f, facingDown: true, name: "DownQuad"));
        var white = content.RegisterMaterial(new AibouMaterial
        { Name = "WhiteDiffuse", Scalars = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.Roughness] = 1.0f, [MaterialParameterNames.Metallic] = 0.0f }, Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = Vector4.One } });

        // Position up quad slightly below eye level so camera sees its top (+Y) face,
        // and down quad slightly above eye level so camera sees its bottom (-Y) face.
        renderer.Scene.AddInstance(upMesh, white, Matrix4x4.CreateTranslation(-1.4f, -0.8f, 0f));
        renderer.Scene.AddInstance(downMesh, white, Matrix4x4.CreateTranslation(1.4f, 0.8f, 0f));

        host.RunFrames(3);
        byte[] rgba = ReadBackbuffer(host, out uint w, out uint h);

        var (ux, uy) = ProjectWorldToPixel(renderer.Scene.Camera, new Vector3(-1.4f, -0.8f, 0f), w, h);
        var (dx, dy) = ProjectWorldToPixel(renderer.Scene.Camera, new Vector3(1.4f, 0.8f, 0f), w, h);

        float upLuma = Luma(Pixel(rgba, w, ux, uy));
        float downLuma = Luma(Pixel(rgba, w, dx, dy));
        Assert.True(upLuma > downLuma + 20f,
            $"Expected up-facing indirect luma ({upLuma:F1}) > down-facing ({downLuma:F1}) + 20.");
    }

    // Helper scene for T8 and T9
    private static (byte R, byte G, byte B, byte A) RenderGiCornerScene(bool enableGi, float skyIntensity, bool enableAo, int frames)
    {
        using IAibouHost host = CreateWarpHost(o =>
        {
            o.EnableSky = true;
            o.EnableSsao = enableAo;
            o.EnableProbeGi = enableGi;
        });
        host.Start();
        var content = host.Services.GetRequiredService<ContentManager>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();

        // Sun shines from (-X, +Y, 0) toward (+X, -Y, 0) so the red wall at x=+1 (facing -X) is brightly lit
        renderer.Scene.SunLight = new DirectionalLight
        {
            Direction = Vector3.Normalize(new Vector3(0.8f, -0.6f, 0f)),
            Color = Vector3.One,
            Intensity = 4.0f,
            CastsShadows = true
        };
        renderer.Scene.Sky.SkyIntensity = skyIntensity;
        renderer.Scene.Sky.IblIntensity = skyIntensity;
        renderer.Scene.GiVolume = new IrradianceVolumeDesc
        {
            Min = new Vector3(-4f, -0.5f, -4f),
            Max = new Vector3(4f, 4.5f, 4f),
            Spacing = 1.0f
        };

        renderer.Scene.Camera = MakeCamera(
            new Vector3(-1.0f, 1.5f, 4.5f),
            new Vector3(0.0f, 0.5f, 0f),
            far: 50f);

        var floor = content.RegisterMesh(LightingTestMeshes.CreatePlane(12f, 12f, name: "Floor"));
        var wall = content.RegisterMesh(LightingTestMeshes.CreateBox(0.3f, 4f, 8f, name: "RedWall"));
        var roof = content.RegisterMesh(LightingTestMeshes.CreateBox(3f, 0.25f, 8f, name: "RoofOccluder"));

        var whiteMat = content.RegisterMaterial(new AibouMaterial
        { Name = "White", Scalars = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.Roughness] = 0.95f, [MaterialParameterNames.Metallic] = 0f }, Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = new Vector4(0.9f, 0.9f, 0.9f, 1f) } });
        var redMat = content.RegisterMaterial(new AibouMaterial
        { Name = "Red", Scalars = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.Roughness] = 0.95f, [MaterialParameterNames.Metallic] = 0f }, Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = new Vector4(0.95f, 0.05f, 0.05f, 1f) } });

        renderer.Scene.AddInstance(floor, whiteMat, Matrix4x4.Identity);
        renderer.Scene.AddInstance(wall, redMat, Matrix4x4.CreateTranslation(1.2f, 2f, 0f));
        // Roof occluder positioned to block direct sun onto the floor near x = -0.3..0.5, while leaving the red wall sunlit
        renderer.Scene.AddInstance(roof, whiteMat, Matrix4x4.CreateTranslation(-1.5f, 1.8f, 0f));

        host.RunFrames(frames);
        byte[] rgba = ReadBackbuffer(host, out uint w, out uint h);

        // Floor point at (0.0, 0.0, 0.0) is shadowed by the roof occluder and right next to the sunlit red wall
        var (px, py) = ProjectWorldToPixel(renderer.Scene.Camera, new Vector3(0.0f, 0f, 0f), w, h);
        return Pixel(rgba, w, px, py);
    }

    // T8: Sunlit red wall bleeds red indirect bounce into shadowed white floor
    [Fact]
    public void Gi_RedWallBleedsIntoShadowedFloor()
    {
        var withGi = RenderGiCornerScene(enableGi: true, skyIntensity: 0.05f, enableAo: false, frames: 60);
        var withoutGi = RenderGiCornerScene(enableGi: false, skyIntensity: 0.05f, enableAo: false, frames: 5);

        float lumaDiff = Luma(withGi) - Luma(withoutGi);
        int rgDiff = (withGi.R - withGi.G) - (withoutGi.R - withoutGi.G);

        Assert.True(lumaDiff >= 10f,
            $"Expected GI luma increase >= 10, got withGi=({withGi.R},{withGi.G},{withGi.B}) vs withoutGi=({withoutGi.R},{withoutGi.G},{withoutGi.B}), diff={lumaDiff:F1}.");
        Assert.True(rgDiff >= 6,
            $"Expected GI red bleed (R-G) increase >= 6, got withGi=({withGi.R},{withGi.G},{withGi.B}) vs withoutGi=({withoutGi.R},{withoutGi.G},{withoutGi.B}), diff={rgDiff}.");
    }

    // T9: Shadowed floor is not black with GI only (SkyIntensity = 0, AO off)
    [Fact]
    public void Gi_ShadowedAreaNotBlackWithGiOnly()
    {
        var withGi = RenderGiCornerScene(enableGi: true, skyIntensity: 0f, enableAo: false, frames: 60);
        var withoutGi = RenderGiCornerScene(enableGi: false, skyIntensity: 0f, enableAo: false, frames: 5);

        Assert.True(Luma(withGi) > 8f,
            $"Expected shadowed floor luma > 8 with GI on, got ({withGi.R},{withGi.G},{withGi.B}).");
        Assert.True(Luma(withoutGi) <= 3f,
            $"Expected shadowed floor luma <= 3 with GI off, got ({withoutGi.R},{withoutGi.G},{withoutGi.B}).");
    }

    // T10: Full lighting stack with 3 views has 0 B steady-state allocations and 0 dropped draws
    [Fact]
    public void LightingStack_ThreeViews_ZeroSteadyStateAllocations()
    {
        using IAibouHost host = CreateWarpHost(o =>
        {
            o.EnableSky = true;
            o.EnableSsao = true;
            o.EnableProbeGi = true;
        });
        host.Start();
        var content = host.Services.GetRequiredService<ContentManager>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();

        var box = content.RegisterMesh(LightingTestMeshes.CreateBox(1f, 1f, 1f));
        var mat = content.RegisterMaterial(new AibouMaterial { Name = "Mat", Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = Vector4.One } });
        for (int i = 0; i < 6; i++)
        {
            renderer.Scene.AddInstance(box, mat, Matrix4x4.CreateTranslation((i - 2.5f) * 2f, 0.5f, 0f));
        }

        // Configure 3 views (main + 2 portal-style secondary views)
        var cam0 = MakeCamera(new Vector3(0f, 3f, 8f), Vector3.Zero);
        var cam1 = MakeCamera(new Vector3(4f, 3f, 6f), Vector3.Zero);
        var cam2 = MakeCamera(new Vector3(-4f, 3f, 6f), Vector3.Zero);
        renderer.Scene.Camera = cam0;
        renderer.Scene.Views[0] = RenderView.FromCamera(in cam0);
        renderer.Scene.Views[1] = RenderView.FromCamera(in cam1);
        renderer.Scene.Views[2] = RenderView.FromCamera(in cam2);
        renderer.Scene.ViewCount = 3;

        float angle = 0f;
        AllocationGate.AssertZeroTotalAllocations(() =>
        {
            angle += 0.5f * (MathF.PI / 180f);
            renderer.Scene.SunLight.Direction = Vector3.Normalize(new Vector3(MathF.Cos(angle) * 0.6f, -0.7f, MathF.Sin(angle) * 0.6f));
            host.RunFrames(1);
        }, warmupFrames: 15, measuredFrames: 30);

        Assert.Equal(0, renderer.DrawsDroppedLastFrame);
    }

    // T11: Resize recreates targets cleanly and sky criteria hold at new dimensions
    [Fact]
    public void Lighting_ResizeRecreatesTargets()
    {
        using IAibouHost host = CreateWarpHost(o =>
        {
            o.EnableSky = true;
            o.EnableSsao = true;
            o.EnableProbeGi = true;
        });
        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        renderer.Scene.Camera = MakeCamera(
            new Vector3(0f, 1.5f, 0f),
            new Vector3(0f, 7.0f, -10f),
            far: 200f, width: 96, height: 64);

        host.RunFrames(2);
        renderer.Resize(96, 64);
        host.RunFrames(5);

        byte[] rgba = ReadBackbuffer(host, out uint w, out uint h);
        Assert.Equal(96u, w);
        Assert.Equal(64u, h);

        var topCenter = Pixel(rgba, w, (int)w / 2, 4);
        Assert.True(topCenter.B > topCenter.R + 25,
            $"Expected sky zenith B > R + 25 after resize, got RGB=({topCenter.R},{topCenter.G},{topCenter.B}).");
        float horizonLuma = RowMeanLuma(rgba, w, 60);
        float zenithLuma = RowMeanLuma(rgba, w, 4);
        Assert.True(horizonLuma > zenithLuma,
            $"Expected horizon luma ({horizonLuma:F1}) > zenith luma ({zenithLuma:F1}) after resize.");
    }
}
