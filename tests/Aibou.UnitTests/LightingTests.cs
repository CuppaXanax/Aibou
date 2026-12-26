using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Platform.Web;
using Aibou.Rendering;
using Aibou.Rendering.Lighting;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;
using Aibou.Rhi.WebGpu;
using Xunit;

namespace Aibou.UnitTests;

[Collection("AllocationGate")]
public sealed class LightingTests
{
    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Aibou.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate Aibou.slnx above test output directory.");
    }

    [Fact]
    public void LightingConstantBlock_Layout_MatchesHlslAndWgsl()
    {
        Assert.Equal(768, Unsafe.SizeOf<LightingConstantBlock>());
        Assert.Equal(80, Unsafe.SizeOf<LocalLightGpuData>());
        Assert.Equal(96, Unsafe.SizeOf<LocalShadowGpuData>());
        Assert.Equal(352, Unsafe.SizeOf<FrameConstantBlock>());
        Assert.Equal(256, (int)Marshal.OffsetOf<FrameConstantBlock>(nameof(FrameConstantBlock.ScreenParams)));
        Assert.Equal(336, (int)Marshal.OffsetOf<FrameConstantBlock>(nameof(FrameConstantBlock.FrameOptions)));
        Assert.Equal(496, Unsafe.SizeOf<ObjectDataBlock>());
        Assert.Equal(480, (int)Marshal.OffsetOf<ObjectDataBlock>(nameof(ObjectDataBlock.HasMotionHistory)));
        Assert.Equal(484, (int)Marshal.OffsetOf<ObjectDataBlock>(nameof(ObjectDataBlock.MotionHistoryPadding0)));
        Assert.Equal(488, (int)Marshal.OffsetOf<ObjectDataBlock>(nameof(ObjectDataBlock.MotionHistoryPadding1)));
        Assert.Equal(492, (int)Marshal.OffsetOf<ObjectDataBlock>(nameof(ObjectDataBlock.MotionHistoryPadding2)));
        ObjectDataBlock[] objectRecords = new ObjectDataBlock[2];
        Assert.Equal((nint)496, Unsafe.ByteOffset(ref objectRecords[0], ref objectRecords[1]));
        Assert.Equal(992, MemoryMarshal.AsBytes(objectRecords.AsSpan()).Length);
        Assert.True(Unsafe.SizeOf<FrameConstantBlock>() <= 512,
            $"Expected per-view FrameConstantBlock <= 512 bytes, got {Unsafe.SizeOf<FrameConstantBlock>()}.");

        Assert.Equal(0, (int)Marshal.OffsetOf<LightingConstantBlock>(nameof(LightingConstantBlock.CascadeViewProj)));
        Assert.Equal(256, (int)Marshal.OffsetOf<LightingConstantBlock>(nameof(LightingConstantBlock.CascadeSplits)));
        Assert.Equal(272, (int)Marshal.OffsetOf<LightingConstantBlock>(nameof(LightingConstantBlock.CascadeTexelWorldSize)));
        Assert.Equal(288, (int)Marshal.OffsetOf<LightingConstantBlock>(nameof(LightingConstantBlock.ShadowParams)));
        Assert.Equal(304, (int)Marshal.OffsetOf<LightingConstantBlock>(nameof(LightingConstantBlock.CameraForward)));
        Assert.Equal(320, (int)Marshal.OffsetOf<LightingConstantBlock>(nameof(LightingConstantBlock.SkySh9)));
        Assert.Equal(464, (int)Marshal.OffsetOf<LightingConstantBlock>(nameof(LightingConstantBlock.PerezA)));
        Assert.Equal(480, (int)Marshal.OffsetOf<LightingConstantBlock>(nameof(LightingConstantBlock.PerezB)));
        Assert.Equal(496, (int)Marshal.OffsetOf<LightingConstantBlock>(nameof(LightingConstantBlock.PerezC)));
        Assert.Equal(512, (int)Marshal.OffsetOf<LightingConstantBlock>(nameof(LightingConstantBlock.PerezD)));
        Assert.Equal(528, (int)Marshal.OffsetOf<LightingConstantBlock>(nameof(LightingConstantBlock.PerezE)));
        Assert.Equal(544, (int)Marshal.OffsetOf<LightingConstantBlock>(nameof(LightingConstantBlock.ZenithYxy)));
        Assert.Equal(560, (int)Marshal.OffsetOf<LightingConstantBlock>(nameof(LightingConstantBlock.SunToward)));
        Assert.Equal(576, (int)Marshal.OffsetOf<LightingConstantBlock>(nameof(LightingConstantBlock.GroundRadiance)));
        Assert.Equal(592, (int)Marshal.OffsetOf<LightingConstantBlock>(nameof(LightingConstantBlock.SkyParams)));
        Assert.Equal(608, (int)Marshal.OffsetOf<LightingConstantBlock>(nameof(LightingConstantBlock.GiGridOrigin)));
        Assert.Equal(624, (int)Marshal.OffsetOf<LightingConstantBlock>(nameof(LightingConstantBlock.GiGridDims)));
        Assert.Equal(640, (int)Marshal.OffsetOf<LightingConstantBlock>(nameof(LightingConstantBlock.TexIndices)));
        Assert.Equal(656, (int)Marshal.OffsetOf<LightingConstantBlock>(nameof(LightingConstantBlock.RsmTexIndices)));
        Assert.Equal(672, (int)Marshal.OffsetOf<LightingConstantBlock>(nameof(LightingConstantBlock.SceneDepthTex)));
        Assert.Equal(688, (int)Marshal.OffsetOf<LightingConstantBlock>(nameof(LightingConstantBlock.ClusterZParams)));
        Assert.Equal(704, (int)Marshal.OffsetOf<LightingConstantBlock>(nameof(LightingConstantBlock.ClusterDims)));
        Assert.Equal(720, (int)Marshal.OffsetOf<LightingConstantBlock>(nameof(LightingConstantBlock.ClusterBuffers)));
        Assert.Equal(736, (int)Marshal.OffsetOf<LightingConstantBlock>(nameof(LightingConstantBlock.LocalShadowParams)));
        Assert.Equal(752, (int)Marshal.OffsetOf<LightingConstantBlock>(nameof(LightingConstantBlock.LocalShadowTex)));

        string[] expectedFields =
        [
            "CascadeViewProj",
            "CascadeSplits",
            "CascadeTexelWorldSize",
            "ShadowParams",
            "CameraForward",
            "SkySh9",
            "PerezA",
            "PerezB",
            "PerezC",
            "PerezD",
            "PerezE",
            "ZenithYxy",
            "SunToward",
            "GroundRadiance",
            "SkyParams",
            "GiGridOrigin",
            "GiGridDims",
            "TexIndices",
            "RsmTexIndices",
            "SceneDepthTex",
            "ClusterZParams",
            "ClusterDims",
            "ClusterBuffers",
            "LocalShadowParams",
            "LocalShadowTex"
        ];

        string mainWgsl = ShaderGraphTestEmitters.WgslSources.MainScene;
        string lightingWgsl = BuiltInShaders.LightingWgsl;

        AssertStructFields(mainWgsl, "LightingConstants", expectedFields);
        AssertStructFields(lightingWgsl, "LightingConstants", expectedFields);
        AssertStructFields(mainWgsl, "FrameConstants",
        [
            "ViewProj", "PrevViewProj", "LightViewProj",
            "CameraPos", "LightDir", "LightColor", "LocalLightCounts", "ScreenParams",
            "VertexSnapResolution", "ViewportRect", "FogParams", "FogColor", "FrameOptions"
        ]);
        AssertStructFields(mainWgsl, "ObjectData",
        [
            "World", "PrevWorld", "MaterialCustom",
            "MorphWeightsCurr0", "MorphWeightsCurr1", "MorphWeightsPrev0", "MorphWeightsPrev1",
            "MorphIndices0", "MorphIndices1",
            "HeadForward", "HeadRight", "HairSpecColor", "OutlineColor",
            "FaceLightDirection", "DepthRimParams", "HairOverlayParams",
            "ToonSubsurfaceColor", "ToonSubsurfaceParams", "ToonSubsurfaceProfile", "ToonShadingParams",
            "ActiveMorphCount", "BoneBaseIndex", "BoneCount", "MorphPageBase",
            "HasMotionHistory", "MotionHistoryPadding0", "MotionHistoryPadding1", "MotionHistoryPadding2"
        ]);
    }

    [Fact]
    public void RendererOptions_RsmUpdateInterval_DefaultsToOne_AndFrameUploadBlockFits1024Bytes()
    {
        var options = new RendererOptions();
        Assert.Equal(1u, options.RsmUpdateInterval);
        Assert.Equal(768, Unsafe.SizeOf<LightingConstantBlock>());
        Assert.True(Unsafe.SizeOf<FrameConstantBlock>() <= 512);
        Assert.Equal(496, Unsafe.SizeOf<ObjectDataBlock>());
    }

    private static void AssertStructFields(string wgsl, string structName, string[] expectedFields)
    {
        var structMatch = Regex.Match(wgsl, $@"struct\s+{structName}\s*\{{(?<body>[^}}]+)\}}", RegexOptions.Singleline);
        Assert.True(structMatch.Success, $"WGSL struct {structName} not found.");
        var fieldMatches = Regex.Matches(structMatch.Groups["body"].Value, @"^\s*(?<name>[A-Za-z_][A-Za-z0-9_]*)\s*:", RegexOptions.Multiline);
        var actual = fieldMatches.Select(m => m.Groups["name"].Value).ToArray();
        Assert.Equal(expectedFields, actual);
    }

    [Fact]
    public void CascadeFitter_Splits_MonotonicAndLastEqualsShadowDistance()
    {
        var cam = CameraState.CreateDefault(1280, 720);
        cam.NearPlane = 0.1f;
        cam.FarPlane = 200f;
        cam.UpdateMatrices(0, enableJitter: false);

        CascadeShadowFitter.Fit(in cam, new Vector3(-0.4f, -0.8f, -0.3f), 50f, 0.75f, 30f, 1024u, out var set);

        Assert.True(set.Splits.X > cam.NearPlane);
        Assert.True(set.Splits.X < set.Splits.Y);
        Assert.True(set.Splits.Y < set.Splits.Z);
        Assert.True(set.Splits.Z < set.Splits.W);
        Assert.InRange(set.Splits.W, 50f - 1e-4f, 50f + 1e-4f);
    }

    [Fact]
    public void CascadeFitter_SliceCorners_InsideTileWithGuard()
    {
        var cam = CameraState.CreateDefault(1280, 720);
        cam.Position = new Vector3(3f, 2.5f, 7f);
        cam.Target = new Vector3(0f, 1f, 0f);
        cam.NearPlane = 0.1f;
        cam.FarPlane = 120f;
        cam.UpdateMatrices(0, enableJitter: false);

        const uint res = 1024u;
        CascadeShadowFitter.Fit(in cam, new Vector3(-0.5f, -0.8f, -0.35f), 50f, 0.75f, 30f, res, out var set);

        float aspect = (float)cam.ViewportWidth / cam.ViewportHeight;
        float tanHalfFovY = MathF.Tan(cam.FovYRadians * 0.5f);
        Matrix4x4.Invert(cam.ViewMatrix, out Matrix4x4 invView);

        float[] splits = [cam.NearPlane, set.Splits.X, set.Splits.Y, set.Splits.Z, set.Splits.W];
        Matrix4x4[] vps = [set.ViewProj0, set.ViewProj1, set.ViewProj2, set.ViewProj3];
        float xyLimit = 1.0f - 4.0f / res + 1e-3f;

        for (int c = 0; c < 4; c++)
        {
            float zn = splits[c];
            float zf = splits[c + 1];
            for (int iz = 0; iz < 2; iz++)
            {
                float z = iz == 0 ? zn : zf;
                float hy = z * tanHalfFovY;
                float hx = hy * aspect;
                for (int ix = -1; ix <= 1; ix += 2)
                {
                    for (int iy = -1; iy <= 1; iy += 2)
                    {
                        Vector3 world = Vector3.Transform(new Vector3(ix * hx, iy * hy, -z), invView);
                        Vector4 clip = Vector4.Transform(new Vector4(world, 1f), vps[c]);
                        float ndcX = clip.X / clip.W;
                        float ndcY = clip.Y / clip.W;
                        float ndcZ = clip.Z / clip.W;

                        Assert.True(MathF.Abs(ndcX) <= xyLimit, $"Cascade {c} corner ndcX={ndcX} exceeded {xyLimit}");
                        Assert.True(MathF.Abs(ndcY) <= xyLimit, $"Cascade {c} corner ndcY={ndcY} exceeded {xyLimit}");
                        Assert.InRange(ndcZ, -1e-4f, 1.0f + 1e-4f);
                    }
                }
            }
        }
    }

    [Fact]
    public void CascadeFitter_SubTexelTranslation_SnapsToIntegerTexels()
    {
        var cam = CameraState.CreateDefault(1280, 720);
        cam.Position = new Vector3(0f, 3f, 8f);
        cam.Target = new Vector3(0f, 1f, 0f);
        cam.UpdateMatrices(0, enableJitter: false);

        const uint res = 1024u;
        Vector3 lightDir = Vector3.Normalize(new Vector3(-0.55f, -0.8f, -0.45f));
        CascadeShadowFitter.Fit(in cam, lightDir, 50f, 0.75f, 30f, res, out var baseline);

        float step = 0.37f * baseline.TexelWorldSizes.X;
        for (int s = 0; s < 20; s++)
        {
            Vector3 delta = new Vector3(step * s, step * 0.5f * s, step * 0.75f * s);
            cam.Position = new Vector3(0f, 3f, 8f) + delta;
            cam.Target = new Vector3(0f, 1f, 0f) + delta;
            cam.UpdateMatrices(0, enableJitter: false);

            CascadeShadowFitter.Fit(in cam, lightDir, 50f, 0.75f, 30f, res, out var cur);

            Assert.Equal(BitConverter.SingleToInt32Bits(baseline.TexelWorldSizes.X), BitConverter.SingleToInt32Bits(cur.TexelWorldSizes.X));
            Assert.Equal(BitConverter.SingleToInt32Bits(baseline.TexelWorldSizes.Y), BitConverter.SingleToInt32Bits(cur.TexelWorldSizes.Y));
            Assert.Equal(BitConverter.SingleToInt32Bits(baseline.TexelWorldSizes.Z), BitConverter.SingleToInt32Bits(cur.TexelWorldSizes.Z));
            Assert.Equal(BitConverter.SingleToInt32Bits(baseline.TexelWorldSizes.W), BitConverter.SingleToInt32Bits(cur.TexelWorldSizes.W));

            Matrix4x4[] vps = [cur.ViewProj0, cur.ViewProj1, cur.ViewProj2, cur.ViewProj3];
            for (int c = 0; c < 4; c++)
            {
                float tx = vps[c].M41 * (res * 0.5f);
                float ty = vps[c].M42 * (res * 0.5f);
                Assert.True(MathF.Abs(tx - MathF.Round(tx)) < 1e-3f, $"Cascade {c} step {s} tx={tx} not snapped.");
                Assert.True(MathF.Abs(ty - MathF.Round(ty)) < 1e-3f, $"Cascade {c} step {s} ty={ty} not snapped.");
            }
        }
    }

    [Fact]
    public void CascadeFitter_CameraYaw_DoesNotChangeExtent()
    {
        var cam = CameraState.CreateDefault(1280, 720);
        cam.Position = new Vector3(0f, 2f, 0f);
        cam.Target = new Vector3(0f, 2f, -5f);
        cam.UpdateMatrices(0, enableJitter: false);

        Vector3 lightDir = Vector3.Normalize(new Vector3(-0.55f, -0.8f, -0.45f));
        CascadeShadowFitter.Fit(in cam, lightDir, 50f, 0.75f, 30f, 1024u, out var baseline);

        for (int deg = 7; deg < 360; deg += 7)
        {
            float rad = deg * (MathF.PI / 180f);
            cam.Target = cam.Position + new Vector3(MathF.Sin(rad) * 5f, 0f, -MathF.Cos(rad) * 5f);
            cam.UpdateMatrices(0, enableJitter: false);
            CascadeShadowFitter.Fit(in cam, lightDir, 50f, 0.75f, 30f, 1024u, out var cur);

            Assert.Equal(BitConverter.SingleToInt32Bits(baseline.TexelWorldSizes.X), BitConverter.SingleToInt32Bits(cur.TexelWorldSizes.X));
            Assert.Equal(BitConverter.SingleToInt32Bits(baseline.TexelWorldSizes.Y), BitConverter.SingleToInt32Bits(cur.TexelWorldSizes.Y));
            Assert.Equal(BitConverter.SingleToInt32Bits(baseline.TexelWorldSizes.Z), BitConverter.SingleToInt32Bits(cur.TexelWorldSizes.Z));
            Assert.Equal(BitConverter.SingleToInt32Bits(baseline.TexelWorldSizes.W), BitConverter.SingleToInt32Bits(cur.TexelWorldSizes.W));
        }
    }

    [Fact]
    public void CascadeFitter_IgnoresJitter()
    {
        var camA = CameraState.CreateDefault(1280, 720);
        camA.UpdateMatrices(3, enableJitter: false);

        var camB = CameraState.CreateDefault(1280, 720);
        camB.UpdateMatrices(3, enableJitter: true);

        Vector3 lightDir = Vector3.Normalize(new Vector3(-0.55f, -0.8f, -0.45f));
        CascadeShadowFitter.Fit(in camA, lightDir, 50f, 0.75f, 30f, 1024u, out var setA);
        CascadeShadowFitter.Fit(in camB, lightDir, 50f, 0.75f, 30f, 1024u, out var setB);

        Assert.Equal(setA.ViewProj0, setB.ViewProj0);
        Assert.Equal(setA.ViewProj1, setB.ViewProj1);
        Assert.Equal(setA.ViewProj2, setB.ViewProj2);
        Assert.Equal(setA.ViewProj3, setB.ViewProj3);
    }

    [Fact]
    public void SkySh_ConstantRadiance_ReconstructsPiIrradiance()
    {
        Span<Vector4> sh9 = stackalloc Vector4[9];
        SkyShProjector.ProjectConstant(Vector3.One, sh9);

        for (int x = -1; x <= 1; x++)
        {
            for (int y = -1; y <= 1; y++)
            {
                for (int z = -1; z <= 1; z++)
                {
                    if (x == 0 && y == 0 && z == 0)
                    {
                        continue;
                    }

                    Vector3 n = Vector3.Normalize(new Vector3(x, y, z));
                    Vector3 e = SkyShProjector.EvaluateIrradiance(sh9, n);
                    Assert.InRange(e.X, MathF.PI - 1e-3f, MathF.PI + 1e-3f);
                    Assert.InRange(e.Y, MathF.PI - 1e-3f, MathF.PI + 1e-3f);
                    Assert.InRange(e.Z, MathF.PI - 1e-3f, MathF.PI + 1e-3f);
                }
            }
        }
    }

    [Fact]
    public void HdrEnvironment_ConstantMapProjectsPiIrradianceAndPreservesSpecularRadiance()
    {
        Vector3 radiance = new(2.0f, 1.0f, 0.5f);
        Vector3[] pixels = Enumerable.Repeat(radiance, 128 * 64).ToArray();
        var environment = new HdrEnvironment(128, 64, pixels);
        Span<Vector4> sh9 = stackalloc Vector4[9];
        HdrEnvironmentLighting.ProjectDiffuseSh9(environment, 1.5f, 0.0f, sh9);

        Vector3 expectedIrradiance = radiance * (1.5f * MathF.PI);
        foreach (Vector3 normal in new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, Vector3.Normalize(new Vector3(1, 2, 3)) })
        {
            Vector3 irradiance = SkyShProjector.EvaluateIrradiance(sh9, normal);
            Assert.InRange(Vector3.Distance(irradiance, expectedIrradiance), 0.0f, 0.015f);
        }

        Vector3 specular = HdrEnvironmentLighting.PrefilterGgx(
            environment, Vector3.UnitY, 0.8f, sampleCount: 64, scale: 1.5f);
        Assert.InRange(Vector3.Distance(specular, radiance * 1.5f), 0.0f, 1e-4f);
    }

    [Fact]
    public void LightingFrameBuilder_EnvironmentScaleAndRotationInvalidateDiffuseSh()
    {
        Vector3 radiance = new(2.0f, 1.0f, 0.5f);
        var environment = new HdrEnvironment(8, 4, Enumerable.Repeat(radiance, 32).ToArray());
        var scene = new RenderScene
        {
            Environment = environment,
            EnvironmentScale = 1.5f,
            EnvironmentRotationRadians = 0.25f
        };
        var builder = new LightingFrameBuilder();
        var options = new RendererOptions();
        var block = default(LightingConstantBlock);

        builder.Build(scene, options, ref block);

        Span<Vector4> sh9 = stackalloc Vector4[9];
        for (int i = 0; i < 9; i++)
        {
            sh9[i] = block.SkySh9[i];
        }
        Vector3 expected = radiance * (scene.EnvironmentScale * MathF.PI);
        Assert.InRange(Vector3.Distance(SkyShProjector.EvaluateIrradiance(sh9, Vector3.UnitY), expected), 0.0f, 0.015f);
        Assert.True(builder.IblDirty);

        builder.IblDirty = false;
        scene.EnvironmentScale = 2.0f;
        builder.Build(scene, options, ref block);
        Assert.True(builder.IblDirty);
        Assert.InRange(
            Vector3.Distance(SkyShProjector.EvaluateIrradiance(MemoryMarshal.CreateSpan(ref block.SkySh9[0], 9), Vector3.UnitY),
                radiance * (scene.EnvironmentScale * MathF.PI)),
            0.0f,
            0.02f);

        builder.IblDirty = false;
        scene.EnvironmentRotationRadians = 0.5f;
        builder.Build(scene, options, ref block);
        Assert.True(builder.IblDirty);
    }

    [Fact]
    public void LightingFrameBuilder_PhysicalDirectionalLuxDoesNotScaleProceduralSky()
    {
        var sun = DirectionalLight.CreateDefault();
        sun.PhotometryMode = LightPhotometryMode.Physical;
        sun.Intensity = 100.0f;
        var scene = new RenderScene { SunLight = sun };
        var builder = new LightingFrameBuilder();
        var options = new RendererOptions();
        var block = default(LightingConstantBlock);
        builder.Build(scene, options, ref block);
        float initialScale = block.ZenithYxy.W;
        Assert.True(builder.IblDirty);

        builder.IblDirty = false;
        sun.Intensity = 1000.0f;
        scene.SunLight = sun;
        builder.Build(scene, options, ref block);

        Assert.Equal(initialScale, block.ZenithYxy.W, 6);
        Assert.False(builder.IblDirty);
    }

    [Fact]
    public void LightingFrameBuilder_PacksPhysicalLocalUnitsAndAttenuationFlags()
    {
        var scene = new RenderScene
        {
            PointLightCount = 1,
            SpotLightCount = 1
        };
        scene.PointLights[0] = new PointLight
        {
            Position = new Vector3(1.0f, 2.0f, 3.0f),
            Range = 20.0f,
            Color = new Vector3(0.4f, 0.2f, 0.1f),
            Intensity = 100.0f,
            PhotometryMode = LightPhotometryMode.Physical,
            SourceRadiusMeters = 0.25f,
            UseRangeAttenuation = false
        };
        scene.SpotLights[0] = new SpotLight
        {
            Position = new Vector3(-1.0f, 1.0f, 2.0f),
            Direction = -Vector3.UnitY,
            Range = 12.0f,
            InnerCosAngle = 0.9f,
            OuterCosAngle = 0.8f,
            Color = Vector3.One,
            Intensity = 50.0f,
            PhotometryMode = LightPhotometryMode.Physical,
            ColorTemperatureKelvin = 3000.0f,
            SourceRadiusMeters = 0.1f,
            UseRangeAttenuation = true
        };

        var builder = new LightingFrameBuilder();
        var block = default(LightingConstantBlock);
        builder.Build(scene, new RendererOptions(), ref block);

        LocalLightGpuData point = builder.LocalLightStaging[0];
        LocalLightGpuData spot = builder.LocalLightStaging[1];
        Assert.Equal(2.0f, point.DirectionAndType.W);
        Assert.Equal(0.25f, point.DirectionAndType.X);
        Assert.Equal(100.0f, point.ColorAndIntensity.W);
        Assert.Equal(1.0f, Vector3.Dot(
            new Vector3(point.ColorAndIntensity.X, point.ColorAndIntensity.Y, point.ColorAndIntensity.Z),
            new Vector3(0.2126f, 0.7152f, 0.0722f)), 5);
        Assert.Equal(5.0f, spot.DirectionAndType.W);
        Assert.Equal(0.1f, spot.SpotAngles.W);
        Assert.Equal(50.0f, spot.ColorAndIntensity.W);
        Assert.Equal(1.0f, Vector3.Dot(
            new Vector3(spot.ColorAndIntensity.X, spot.ColorAndIntensity.Y, spot.ColorAndIntensity.Z),
            new Vector3(0.2126f, 0.7152f, 0.0722f)), 5);
    }

    [Fact]
    public void HdrEnvironment_BlackMapUsesUniformSpherePdf()
    {
        var environment = new HdrEnvironment(8, 4, new Vector3[32]);
        HdrEnvironmentDistribution distribution = HdrEnvironmentLighting.CreateDistribution(environment);
        Assert.True(distribution.IsUniformSphere);

        float expectedPdf = 1.0f / (4.0f * MathF.PI);
        float integral = 0.0f;
        for (int y = 0; y < environment.Height; y++)
        {
            for (int x = 0; x < environment.Width; x++)
            {
                Vector3 direction = DirectionForLatLong(x, y, environment.Width, environment.Height);
                Assert.Equal(expectedPdf, distribution.Pdf(direction), precision: 6);
                integral += distribution.Pdf(direction) * HdrEnvironmentLighting.TexelSolidAngle(
                    environment.Width, environment.Height, y);
            }
        }

        Assert.InRange(integral, 0.9999f, 1.0001f);
        Vector3 sampled = distribution.Sample(new Vector3(0.37f, 0.61f, 0.82f), 0.0f, out float samplePdf);
        Assert.InRange(sampled.Length(), 0.99999f, 1.00001f);
        Assert.Equal(expectedPdf, samplePdf, precision: 6);
    }

    [Fact]
    public void HdrEnvironment_SolidAnglePdfNormalizesAndBrightTexelRotatesTogether()
    {
        const int width = 16;
        const int height = 8;
        Vector3[] pixels = new Vector3[width * height];
        pixels[2 * width + 3] = new Vector3(30.0f, 20.0f, 10.0f);
        pixels[4 * width + 12] = new Vector3(2.0f, 4.0f, 6.0f);
        var environment = new HdrEnvironment(width, height, pixels);
        HdrEnvironmentDistribution distribution = HdrEnvironmentLighting.CreateDistribution(environment);

        const float rotation = 0.73f;
        float integral = 0.0f;
        for (int y = 0; y < height; y++)
        {
            float omega = HdrEnvironmentLighting.TexelSolidAngle(width, height, y);
            for (int x = 0; x < width; x++)
            {
                Vector3 local = DirectionForLatLong(x, y, width, height);
                Vector3 world = HdrEnvironmentLighting.ToWorldDirection(local, rotation);
                integral += distribution.Pdf(world, rotation) * omega;
            }
        }
        Assert.InRange(integral, 0.9999f, 1.0001f);

        Vector3 hotTexel = DirectionForLatLong(3, 2, width, height);
        Vector3 worldHotTexel = HdrEnvironmentLighting.ToWorldDirection(hotTexel, rotation);
        Vector3 sampled = HdrEnvironmentLighting.Sample(environment, worldHotTexel, rotation);
        Assert.InRange(Vector3.Distance(pixels[2 * width + 3], sampled), 0.0f, 1e-4f);

        Vector3 sampledWithoutRotation = HdrEnvironmentLighting.Sample(environment, worldHotTexel);
        Assert.NotEqual(sampled, sampledWithoutRotation);

        Span<Vector4> unrotatedSh = stackalloc Vector4[9];
        Span<Vector4> rotatedSh = stackalloc Vector4[9];
        HdrEnvironmentLighting.ProjectDiffuseSh9(environment, 1.0f, 0.0f, unrotatedSh);
        HdrEnvironmentLighting.ProjectDiffuseSh9(environment, 1.0f, rotation, rotatedSh);
        Vector3 localNormal = Vector3.Normalize(new Vector3(-0.3f, 0.7f, -0.6f));
        Vector3 worldNormal = HdrEnvironmentLighting.ToWorldDirection(localNormal, rotation);
        Vector3 localIrradiance = SkyShProjector.EvaluateIrradiance(unrotatedSh, localNormal);
        Vector3 worldIrradiance = SkyShProjector.EvaluateIrradiance(rotatedSh, worldNormal);
        Assert.InRange(Vector3.Distance(localIrradiance, worldIrradiance), 0.0f, 1e-4f);

        Vector3 importanceSample = distribution.Sample(new Vector3(0.2f, 0.5f, 0.5f), rotation, out float pdf);
        Assert.True(pdf > 0.0f);
        Assert.InRange(importanceSample.Length(), 0.99999f, 1.00001f);
        Assert.Equal(pdf, distribution.Pdf(importanceSample, rotation), precision: 5);
    }

    private static Vector3 DirectionForLatLong(int x, int y, int width, int height)
    {
        float phi = 2.0f * MathF.PI * ((x + 0.5f) / width - 0.5f);
        float theta = MathF.PI * (y + 0.5f) / height;
        float sinTheta = MathF.Sin(theta);
        return new Vector3(sinTheta * MathF.Sin(phi), MathF.Cos(theta), -sinTheta * MathF.Cos(phi));
    }

    [Fact]
    public void SkySh_Preetham_MatchesMonteCarloIrradiance()
    {
        Vector3 sunToward = Vector3.Normalize(new Vector3(0.4f, 0.65f, 0.3f));
        var sky = PreethamSkyModel.Compute(sunToward, 2.5f);
        float scale = 0.05f;
        Vector3 groundAlbedo = new(0.18f, 0.16f, 0.14f);

        Span<Vector4> sh9 = stackalloc Vector4[9];
        SkyShProjector.Project(in sky, groundAlbedo, scale, sh9, out Vector3 groundRadiance);

        Vector3[] normals =
        [
            Vector3.UnitX, -Vector3.UnitX,
            Vector3.UnitY, -Vector3.UnitY,
            Vector3.UnitZ, -Vector3.UnitZ
        ];

        const int mcSamples = 16384;
        const float goldenAngle = 2.39996323f;

        foreach (var n in normals)
        {
            Vector3 mc = Vector3.Zero;
            for (int i = 0; i < mcSamples; i++)
            {
                float z = 1.0f - 2.0f * (i + 0.5f) / mcSamples;
                float r = MathF.Sqrt(MathF.Max(0.0f, 1.0f - z * z));
                float phi = i * goldenAngle;
                Vector3 d = new(r * MathF.Cos(phi), z, r * MathF.Sin(phi));
                float ndotl = Vector3.Dot(n, d);
                if (ndotl <= 0f)
                {
                    continue;
                }

                Vector3 rad = d.Y >= 0f ? sky.Evaluate(d) * scale : groundRadiance;
                mc += rad * ndotl;
            }
            mc *= (4.0f * MathF.PI) / mcSamples;

            Vector3 shE = SkyShProjector.EvaluateIrradiance(sh9, n);
            float mcLum = mc.X * 0.2126f + mc.Y * 0.7152f + mc.Z * 0.0722f;
            float shLum = shE.X * 0.2126f + shE.Y * 0.7152f + shE.Z * 0.0722f;
            float relErr = MathF.Abs(shLum - mcLum) / MathF.Max(mcLum, 1e-4f);
            Assert.True(relErr <= 0.03f, $"Normal {n}: SH lum={shLum:F4}, MC lum={mcLum:F4}, relErr={relErr:P2}");
        }
    }

    [Fact]
    public void Preetham_FiniteAndNonNegative_ForAllSunElevations()
    {
        const float goldenAngle = 2.39996323f;
        for (int elevDeg = -10; elevDeg <= 90; elevDeg += 10)
        {
            float rad = elevDeg * (MathF.PI / 180f);
            Vector3 sun = new(0f, MathF.Sin(rad), MathF.Cos(rad));
            var model = PreethamSkyModel.Compute(sun, 2.5f);

            for (int i = 0; i < 256; i++)
            {
                float z = 1.0f - 2.0f * (i + 0.5f) / 256f;
                float r = MathF.Sqrt(MathF.Max(0.0f, 1.0f - z * z));
                float phi = i * goldenAngle;
                Vector3 d = new(r * MathF.Cos(phi), z, r * MathF.Sin(phi));
                Vector3 rgb = model.Evaluate(d);

                Assert.True(float.IsFinite(rgb.X) && rgb.X >= 0f);
                Assert.True(float.IsFinite(rgb.Y) && rgb.Y >= 0f);
                Assert.True(float.IsFinite(rgb.Z) && rgb.Z >= 0f);
            }

            // Azimuth symmetry around sun plane (X -> -X)
            Vector3 left = model.Evaluate(Vector3.Normalize(new Vector3(-0.35f, 0.5f, 0.7f)));
            Vector3 right = model.Evaluate(Vector3.Normalize(new Vector3(0.35f, 0.5f, 0.7f)));
            Assert.True(Vector3.Distance(left, right) < 1e-4f);
        }
    }

    [Fact]
    public void IrradianceVolumeLayout_RoundTripsAllProbes()
    {
        const int dimX = 32;
        const int dimY = 16;
        const int dimZ = 32;
        var (w, h) = IrradianceVolumeLayout.AtlasSize(dimX, dimY, dimZ);
        Assert.True(w <= 96u && h <= 512u);

        for (int k = 0; k < dimZ; k++)
        {
            for (int j = 0; j < dimY; j++)
            {
                for (int i = 0; i < dimX; i++)
                {
                    for (int ch = 0; ch < 3; ch++)
                    {
                        var (tx, ty) = IrradianceVolumeLayout.ProbeTexel(i, j, k, ch, dimY);
                        Assert.True(IrradianceVolumeLayout.TryDecode(tx, ty, dimX, dimY, dimZ, out int di, out int dj, out int dk, out int dch));
                        Assert.Equal(i, di);
                        Assert.Equal(j, dj);
                        Assert.Equal(k, dk);
                        Assert.Equal(ch, dch);
                    }
                }
            }
        }
    }

    [Fact]
    public void GiTrilinearWeights_SumToOne()
    {
        var desc = IrradianceVolumeDesc.CreateDefault();
        var (dx, dy, dz) = IrradianceVolumeLayout.ComputeDimensions(in desc);
        var rng = new Random(1337);
        Span<float> weights = stackalloc float[8];

        for (int t = 0; t < 100; t++)
        {
            Vector3 pos = new(
                desc.Min.X + (float)rng.NextDouble() * (desc.Max.X - desc.Min.X),
                desc.Min.Y + (float)rng.NextDouble() * (desc.Max.Y - desc.Min.Y),
                desc.Min.Z + (float)rng.NextDouble() * (desc.Max.Z - desc.Min.Z));

            IrradianceVolumeLayout.ComputeTrilinearWeights(pos, desc.Min, 1f / desc.Spacing, dx, dy, dz, weights);

            float sum = 0f;
            for (int i = 0; i < 8; i++)
            {
                Assert.True(weights[i] >= -1e-6f && weights[i] <= 1.0f + 1e-6f);
                sum += weights[i];
            }
            Assert.InRange(sum, 1.0f - 1e-5f, 1.0f + 1e-5f);
        }
    }

    [Fact]
    public void LightingFrameBuilder_ZeroAllocation()
    {
        var scene = new RenderScene();
        var options = new RendererOptions();
        var builder = new LightingFrameBuilder();
        var block = default(LightingConstantBlock);
        float angle = 0f;

        AllocationGate.AssertZeroAllocation(() =>
        {
            angle += 0.02f;
            scene.SunLight.Direction = Vector3.Normalize(new Vector3(MathF.Cos(angle), -0.6f, MathF.Sin(angle)));
            scene.Camera.UpdateMatrices(0, enableJitter: false);
            builder.Build(scene, options, ref block);
        }, warmupFrames: 60, measuredFrames: 200);
    }

    private sealed class StateCapturePass : IRenderPass
    {
        public string Name => "StateCapturePass";
        public RenderPassStage Stage => RenderPassStage.Geometry;
        public int Order => 0;

        private RenderGraphResourceId _tex;

        public void Setup(RenderGraphBuilder builder)
        {
            _tex = builder.DeclareTransientTexture("PersistentTex", new RhiTextureDesc(
                16, 16, RhiFormat.R16G16B16A16_Float,
                RhiTextureUsage.RenderTarget | RhiTextureUsage.ShaderResource));
            builder.UseTexture(_tex, RhiResourceState.ShaderResource);
        }

        public void Execute(RenderGraphContext context)
        {
        }
    }

    [Fact]
    public void RenderGraph_PooledTextureState_PersistsAcrossFrames()
    {
        var bridge = new NullWebGpuBridge();
        using var device = new WebGpuRhiDevice(new WebGpuRhiOptions { InitialWidth = 32, InitialHeight = 32, Bridge = bridge });
        using var graph = new RenderGraph(device);
        graph.AddPass(new StateCapturePass());

        var scene = new RenderScene();

        // Frame 0: texture starts in RenderTarget and transitions to ShaderResource (1 barrier)
        device.BeginFrame();
        var cmd0 = device.AcquireCommandList();
        graph.BeginFrame();
        graph.CompileAndExecute(cmd0, scene, null!, 0, 0.0);
        int frame0Barriers = graph.LastFrameBarrierCount;
        device.Submit(cmd0);
        device.EndFrame();

        // Frame 1: texture must remember ShaderResource state (0 redundant barriers)
        device.BeginFrame();
        var cmd1 = device.AcquireCommandList();
        graph.BeginFrame();
        graph.CompileAndExecute(cmd1, scene, null!, 1, 0.016);
        int frame1Barriers = graph.LastFrameBarrierCount;
        device.Submit(cmd1);
        device.EndFrame();

        Assert.Equal(1, frame0Barriers);
        Assert.Equal(0, frame1Barriers);
    }

    [Fact]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000", Justification = "The WebGPU render graph owns and disposes the pass when the graph is disposed.")]
    public void RenderGraph_Dispose_DisposesOwnedPassesOnce()
    {
        using var device = new WebGpuRhiDevice(new WebGpuRhiOptions
        {
            InitialWidth = 32,
            InitialHeight = 32,
            Bridge = new NullWebGpuBridge()
        });
        var graph = new RenderGraph(device);
        var pass = new DisposalProbePass();
        graph.AddPass(pass);

        graph.Dispose();
        graph.Dispose();

        Assert.Equal(1, pass.DisposeCount);
        Assert.Equal(0, graph.PassCount);
    }

    private sealed class DisposalProbePass : IRenderPass, IDisposable
    {
        public string Name => nameof(DisposalProbePass);
        public RenderPassStage Stage => RenderPassStage.PostProcess;
        public int Order => 0;
        public int DisposeCount { get; private set; }
        public void Setup(RenderGraphBuilder builder) { }
        public void Execute(RenderGraphContext context) { }
        public void Dispose() => DisposeCount++;
    }

    private sealed class InspectingWebGpuBridge : IWebGpuNativeBridge
    {
        private readonly NullWebGpuBridge _inner = new() { PreferredCanvasFormat = RhiFormat.B8G8R8A8_UNorm };
        public int Slot8CbBindings { get; private set; }
        public int LightProfileSrvBindings { get; private set; }
        public int SetTexSlots1To3InRenderPass { get; private set; }
        public int RecordedDispatches => _inner.RecordedDispatches;

        public string AdapterName => _inner.AdapterName;
        public bool IsSoftwareAdapter => _inner.IsSoftwareAdapter;
        public RhiFormat PreferredCanvasFormat => _inner.PreferredCanvasFormat;
        public void CreateBuffer(uint handle, in RhiBufferDesc desc) => _inner.CreateBuffer(handle, in desc);
        public void DestroyBuffer(uint handle) => _inner.DestroyBuffer(handle);
        public void WriteBuffer(uint handle, ReadOnlySpan<byte> data, ulong dstOffsetBytes) => _inner.WriteBuffer(handle, data, dstOffsetBytes);
        public void CreateTexture(uint handle, in RhiTextureDesc desc) => _inner.CreateTexture(handle, in desc);
        public void DestroyTexture(uint handle) => _inner.DestroyTexture(handle);
        public void WriteTexture2D(uint handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height) => _inner.WriteTexture2D(handle, rgbaPixels, width, height);
        public void WriteTextureRegion2D(uint handle, ReadOnlySpan<byte> rgbaPixels, uint x, uint y, uint width, uint height, uint sourceRowStrideBytes = 0) => _inner.WriteTextureRegion2D(handle, rgbaPixels, x, y, width, height, sourceRowStrideBytes);
        public void WriteTextureMip(uint handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height, uint mipLevel) => _inner.WriteTextureMip(handle, rgbaPixels, width, height, mipLevel);
        public void CreateGraphicsPipeline(uint handle, RhiGraphicsPipelineDesc desc) => _inner.CreateGraphicsPipeline(handle, desc);
        public void CreateComputePipeline(uint handle, RhiComputePipelineDesc desc) => _inner.CreateComputePipeline(handle, desc);
        public void DestroyPipeline(uint handle) => _inner.DestroyPipeline(handle);
        public void ConfigureSurface(string canvasId, uint width, uint height) => _inner.ConfigureSurface(canvasId, width, height);
        public void BeginFrame() => _inner.BeginFrame();
        public void SubmitAndPresent() => _inner.SubmitAndPresent();
        public void Dispose() => _inner.Dispose();

        public void SubmitCommandStream(ReadOnlySpan<byte> commandStream)
        {
            _inner.SubmitCommandStream(commandStream);
            Slot8CbBindings = 0;
            LightProfileSrvBindings = 0;
            SetTexSlots1To3InRenderPass = 0;

            int pos = 0;
            bool inPass = false;
            while (pos < commandStream.Length)
            {
                var op = (WebGpuCommandOpcode)commandStream[pos++];
                switch (op)
                {
                    case WebGpuCommandOpcode.BeginRenderPass:
                        {
                            inPass = true;
                            byte colorCount = commandStream[pos++];
                            for (int i = 0; i < colorCount; i++)
                            {
                                pos += 4;
                                if (commandStream[pos++] != 0)
                                {
                                    pos += 16;
                                }
                            }
                            uint depthHandle = BinaryPrimitives.ReadUInt32LittleEndian(commandStream.Slice(pos, 4));
                            pos += 4;
                            if (depthHandle != 0)
                            {
                                if (commandStream[pos++] != 0)
                                {
                                    pos += 5;
                                }
                            }
                            break;
                        }
                    case WebGpuCommandOpcode.EndRenderPass:
                        inPass = false;
                        break;
                    case WebGpuCommandOpcode.SetViewport:
                        pos += 24;
                        break;
                    case WebGpuCommandOpcode.SetScissor:
                        pos += 16;
                        break;
                    case WebGpuCommandOpcode.SetPipeline:
                    case WebGpuCommandOpcode.SetStencilReference:
                        pos += 4;
                        break;
                    case WebGpuCommandOpcode.SetRootConstants:
                        pos += 12;
                        break;
                    case WebGpuCommandOpcode.SetConstantBuffer:
                        {
                            uint slot = BinaryPrimitives.ReadUInt32LittleEndian(commandStream.Slice(pos, 4));
                            if (slot == RootSlots.LightingCb)
                            {
                                Slot8CbBindings++;
                            }

                            pos += 16;
                            break;
                        }
                    case WebGpuCommandOpcode.SetShaderResourceBuffer:
                        {
                            uint slot = BinaryPrimitives.ReadUInt32LittleEndian(commandStream.Slice(pos, 4));
                            if (slot == 18)
                            {
                                LightProfileSrvBindings++;
                            }

                            pos += 16;
                            break;
                        }
                    case WebGpuCommandOpcode.SetUnorderedAccessBuffer:
                        pos += 16;
                        break;
                    case WebGpuCommandOpcode.SetTexture:
                        {
                            uint slot = BinaryPrimitives.ReadUInt32LittleEndian(commandStream.Slice(pos, 4));
                            if (inPass && slot >= 1u && slot <= 3u)
                            {
                                SetTexSlots1To3InRenderPass++;
                            }

                            pos += 8;
                            break;
                        }
                    case WebGpuCommandOpcode.SetVertexBuffer:
                        pos += 16;
                        break;
                    case WebGpuCommandOpcode.SetIndexBuffer:
                        pos += 9;
                        break;
                    case WebGpuCommandOpcode.DrawIndexedInstanced:
                        pos += 20;
                        break;
                    case WebGpuCommandOpcode.DrawInstanced:
                        pos += 16;
                        break;
                    case WebGpuCommandOpcode.Dispatch:
                        pos += 12;
                        break;
                    case WebGpuCommandOpcode.CopyBuffer:
                        pos += 32;
                        break;
                    default:
                        pos = commandStream.Length;
                        break;
                }
            }
        }
    }

    [Fact]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000", Justification = "The host-owned WebGPU device disposes its bridge during host shutdown.")]
    public void WebGpu_LightingStack_ZeroAllocAndCorrectStream()
    {
        var bridge = new InspectingWebGpuBridge();
        using IAibouHost host = AibouHostBuilder.Create()
            .UseWebPlatform(o =>
            {
                o.Width = 128;
                o.Height = 128;
            })
            .UseWebGpuRhi(o =>
            {
                o.InitialWidth = 128;
                o.InitialHeight = 128;
                o.Bridge = bridge;
            })
            .AddContentSystem()
            .AddStandard3DRenderer(o =>
            {
                o.Width = 128;
                o.Height = 128;
                o.EnableSky = true;
                o.EnableSsao = true;
                o.EnableProbeGi = true;
            })
            .Build();

        host.Start();
        var content = host.Services.GetRequiredService<ContentManager>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var mesh = content.RegisterMesh(new AibouMesh
        {
            Name = "Tri",
            Vertices =
            [
                new AibouVertex { Position = new(-1f, -1f, 0f), Normal = Vector3.UnitZ, TexCoord = Vector2.Zero },
                new AibouVertex { Position = new(1f, -1f, 0f), Normal = Vector3.UnitZ, TexCoord = Vector2.UnitX },
                new AibouVertex { Position = new(0f, 1f, 0f), Normal = Vector3.UnitZ, TexCoord = Vector2.UnitY }
            ],
            Indices = [0u, 1u, 2u],
            Bounds = new BoundingBox(new(-1f, -1f, 0f), new(1f, 1f, 0f))
        });
        var mat = content.RegisterMaterial(new AibouMaterial { Name = "Mat", Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = Vector4.One } });
        renderer.Scene.AddInstance(mesh, mat, Matrix4x4.Identity);

        AllocationGate.AssertZeroTotalAllocations(() => host.RunFrames(1), warmupFrames: 15, measuredFrames: 30);

        var rhi = (WebGpuRhiDevice)host.Services.GetRequiredService<IRhiDevice>();
        Assert.Equal(0, rhi.RootConstantRingOverflows);
        Assert.Equal(0, bridge.RecordedDispatches);
        Assert.True(bridge.Slot8CbBindings >= 1, $"Expected slot-8 CB bindings >= 1, got {bridge.Slot8CbBindings}.");
        Assert.True(bridge.LightProfileSrvBindings >= 1, $"Expected lighting profile SRV slot-18 bindings >= 1, got {bridge.LightProfileSrvBindings}.");
        Assert.True(bridge.SetTexSlots1To3InRenderPass >= 3, $"Expected SetTexture slots 1..3 inside render pass >= 3, got {bridge.SetTexSlots1To3InRenderPass}.");
    }

    [Fact]
    public void WebGpuJs_LightingLayouts_Present()
    {
        string root = FindRepoRoot();
        string assets = Path.Combine(root, "src", "graphics", "Aibou.Rhi.WebGpu", "wwwroot");
        string resources = File.ReadAllText(Path.Combine(assets, "resources.js"));
        string pipelines = File.ReadAllText(Path.Combine(assets, "pipelines.js"));
        string decoder = File.ReadAllText(Path.Combine(assets, "command-decoder.js"));

        Assert.Contains("lightingGroup2Layout", resources, StringComparison.Ordinal);
        Assert.Contains("'fullscreen'", pipelines, StringComparison.Ordinal);
        Assert.Contains("case 8:", decoder, StringComparison.Ordinal);

        // Verify lightingGroup2Layout includes bindings 0..13 and 15 (shadow, IBL, GI, hair, depth, clustered lights, local shadows, profiles, baked lightmap).
        var layoutMatch = Regex.Match(resources, @"lightingGroup2Layout\s*=\s*state\.gpuDevice\.createBindGroupLayout\(\{\s*entries:\s*\[(?<body>.*?)\],?\s*\}\);", RegexOptions.Singleline);
        Assert.True(layoutMatch.Success, "lightingGroup2Layout definition not found in resources.js.");
        int entryCount = Regex.Matches(layoutMatch.Groups["body"].Value, @"binding:\s*\d+").Count;
        Assert.Equal(15, entryCount);
        Assert.Contains("binding: 13, visibility: GPUShaderStage.FRAGMENT, buffer: { type: 'read-only-storage' }", resources, StringComparison.Ordinal);
        Assert.Contains("binding: 15, visibility: GPUShaderStage.FRAGMENT, texture: { sampleType: 'unfilterable-float' }", resources, StringComparison.Ordinal);
        string bindGroups = File.ReadAllText(Path.Combine(assets, "bind-groups.js"));
        Assert.Contains("{ binding: 13, resource: { buffer: requireResource(lightProfileBuf) } }", bindGroups, StringComparison.Ordinal);
        Assert.Contains("{ binding: 15, resource: requireResource(bakedLightmapView) }", bindGroups, StringComparison.Ordinal);
        Assert.Contains("lightProfileHandle", decoder, StringComparison.Ordinal);

        // Verify 4 color formats supported in main pipeline creation
        Assert.Contains("colorFormat3", pipelines, StringComparison.Ordinal);

        // Verify the generated main scene WGSL @group(2) bindings match lightingGroup2Layout types 1:1
        string wgsl = ShaderGraphTestEmitters.WgslSources.MainScene;
        Assert.Contains("@group(2) @binding(0) var shadowMapTex : texture_depth_2d;", wgsl, StringComparison.Ordinal);
        Assert.Contains("@group(2) @binding(1) var shadowSampler : sampler;", wgsl, StringComparison.Ordinal);
        Assert.Contains("@group(2) @binding(2) var iblAtlasTex : texture_2d<f32>;", wgsl, StringComparison.Ordinal);
        Assert.Contains("@group(2) @binding(3) var linearClamp : sampler;", wgsl, StringComparison.Ordinal);
        Assert.Contains("@group(2) @binding(4) var giProbesTex : texture_2d<f32>;", wgsl, StringComparison.Ordinal);
        Assert.Contains("@group(2) @binding(6) var hairShadowMaskTex : texture_2d<f32>;", wgsl, StringComparison.Ordinal);
        Assert.Contains("@group(2) @binding(8) var<storage, read> localLights : array<LocalLightData>;", wgsl, StringComparison.Ordinal);
        Assert.Contains("@group(2) @binding(9) var<storage, read> lightGrid : array<vec2<u32>>;", wgsl, StringComparison.Ordinal);
        Assert.Contains("@group(2) @binding(10) var<storage, read> clusterLightIndices : array<u32>;", wgsl, StringComparison.Ordinal);
        Assert.Contains("@group(2) @binding(11) var<storage, read> localShadowData : array<LocalShadowData>;", wgsl, StringComparison.Ordinal);
        Assert.Contains("@group(2) @binding(12) var localShadowAtlas : texture_depth_2d;", wgsl, StringComparison.Ordinal);
        Assert.Contains("@group(2) @binding(13) var<storage, read> lightProfileData : array<f32>;", wgsl, StringComparison.Ordinal);
        Assert.Contains("@group(2) @binding(15) var bakedLightmapTex : texture_2d<f32>;", wgsl, StringComparison.Ordinal);
    }
}
