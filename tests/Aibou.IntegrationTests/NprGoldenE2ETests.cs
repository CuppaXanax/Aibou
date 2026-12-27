using System.Numerics;
using System.Runtime.CompilerServices;
using Aibou.Core.Deformation;
using Aibou.Animation;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.GameTest.Rendering;
using Aibou.Rendering;
using Aibou.Rendering.Materials;
using Aibou.RHI;
using Aibou.RHI.D3D12;
using Xunit;

namespace Aibou.IntegrationTests;

/// <summary>
/// The NPR slice of the lookdev build-verification plan (ADR-0033): a deterministic D3D12 (WARP) close-up of a procedural
/// face and hair, supersampled in linear light, captured at rest and after a head turn, and compared with committed goldens
/// by RMSE and SSIM. Failures write expected, actual, heat-map, and side-by-side artifacts.
/// </summary>
[Trait(TestCategory.Name, TestCategory.Gpu)]
public sealed class NprGoldenE2ETests
{
    private const uint OutputSize = 192;
    private const int Supersample = 2;
    private const uint RenderSize = OutputSize * Supersample;

    // WARP is bit-stable for a fixed build; the slack absorbs driver/compiler updates, not content changes.
    private const double MaxRootMeanSquareError = 2.0;
    private const double MinStructuralSimilarity = 0.98;

    [Fact]
    public void FaceAndHairCloseUp_MatchesGoldensAtRestAndAfterHeadTurn()
    {
        if (!OperatingSystem.IsWindows())
        {
            if (ReleaseEvidenceProbeReports.IsEnabled)
            {
                throw new PlatformNotSupportedException("The NPR golden release probe requires the Windows D3D12 WARP runner.");
            }
            return;
        }

        var host = AibouHostBuilder.Create()
            .UseD3D12RHI(o =>
            {
                o.InitialWidth = RenderSize;
                o.InitialHeight = RenderSize;
                o.AdapterPreference = RHIAdapterPreference.Software;
            })
            .AddContentSystem()
            .AddAnimationSystem(maxInstances: 4)
            .AddStandard3DRenderer(o =>
            {
                o.Width = RenderSize;
                o.Height = RenderSize;
                o.ShadowMapSize = 1024;
                o.ShadowDistance = 3f;
                o.EnableSky = false;
                o.EnableSsao = false;
                o.EnableProbeGi = false;
                o.EnableBloom = false;
                o.EnableFxaa = false;
                o.EnableTaa = false;
                o.EnableTemporalJitter = false;
                o.EnableMotionBlur = false;
            })
            .Build();
        using (host)
        {
            host.Start();
            var renderer = host.Services.GetRequiredService<RendererSubsystem>();
            var content = host.Services.GetRequiredService<ContentManager>();
            var animation = host.Services.GetRequiredService<AnimationSubsystem>();
            var device = host.Services.GetRequiredService<IRHIDevice>();
            MaterialRegistry materials = renderer.Materials ?? throw new InvalidOperationException("Renderer has no material registry.");

            DeformationHandle pose = animation.CreateInstance(content.RegisterSkeleton(NprGoldenFixture.CreateSkeleton()));
            var ink = new Vector3(0.10f, 0.06f, 0.08f);
            AddPart(NprGoldenFixture.CreateFace(), NprGoldenFixture.CreateMaterial("Face",
                new Vector3(1f, 0.86f, 0.78f), new Vector3(0.93f, 0.70f, 0.68f), 0.0008f, 1f, ink));
            AddPart(NprGoldenFixture.CreateHair(), NprGoldenFixture.CreateMaterial("Hair",
                new Vector3(0.30f, 0.34f, 0.62f), new Vector3(0.62f, 0.62f, 0.86f), 0.0015f, 1.25f, ink));
            // Eyes ask for a pixel floor but have zero outline width; the floor must not invent an outline around them.
            AddPart(NprGoldenFixture.CreateEyes(), NprGoldenFixture.CreateMaterial("Eyes",
                new Vector3(0.16f, 0.09f, 0.12f), Vector3.One, 0f, 1.25f, ink));

            RenderScene scene = renderer.Scene;
            scene.Tonemap = TonemapMode.None;
            scene.Exposure = 1f;
            scene.VignetteStrength = 0f;
            scene.PointLightCount = 0;
            scene.SunLight.Direction = Vector3.Normalize(new Vector3(-0.45f, -0.50f, -0.74f));
            scene.SunLight.Color = Vector3.One;
            scene.SunLight.Intensity = MathF.PI;
            scene.Camera.FovYRadians = 30f * MathF.PI / 180f;
            scene.Camera.Target = NprGoldenFixture.FaceCenter + new Vector3(0f, 0.005f, 0f);
            scene.Camera.Position = scene.Camera.Target + new Vector3(0.10f, 0.02f, 0.62f);

            GameTestFrameCapture rest = Capture(host, device);
            animation.SetJointLocalOverride(pose, NprGoldenFixture.HeadJoint, NprGoldenFixture.HeadPose(yaw: 0.55f, pitch: 0.12f));
            GameTestFrameCapture turned = Capture(host, device);
            animation.ClearJointLocalOverrides(pose);
            GameTestFrameCapture restAgain = Capture(host, device);

            string artifacts = ArtifactDirectory();
            GameTestVisualCapture.AssertFrameNotBlank(rest, minDistinctColors: 24, label: "rest");
            GameTestVisualCapture.AssertVisualChange(rest, turned, minMeanRgbDiff: 2f, label: "head turn");
            GameTestImageDifference repeat = GameTestImageComparison.Compare(rest, restAgain);
            if (repeat.MaxAbsoluteError != 0)
            {
                GameTestImageComparison.CreateSheet(rest, restAgain, GameTestImageComparison.CreateDifferenceHeatmap(rest, restAgain))
                    .SavePng(Path.Combine(artifacts, "npr-face-hair-determinism.sheet.png"));
                Assert.Fail($"Restoring the rest pose did not reproduce the first render: {repeat}.");
            }

            GameTestGoldenImage.AssertMatches(rest, GoldenPath("npr-face-hair-rest.png"), artifacts,
                MaxRootMeanSquareError, MinStructuralSimilarity);
            GameTestGoldenImage.AssertMatches(turned, GoldenPath("npr-face-hair-turn.png"), artifacts,
                MaxRootMeanSquareError, MinStructuralSimilarity);

            GameTestImageDifference restMetrics = GameTestImageComparison.Compare(
                GameTestFrameCapture.LoadPng(GoldenPath("npr-face-hair-rest.png")),
                rest);
            GameTestImageDifference turnMetrics = GameTestImageComparison.Compare(
                GameTestFrameCapture.LoadPng(GoldenPath("npr-face-hair-turn.png")),
                turned);
            if (ReleaseEvidenceProbeReports.IsEnabled)
            {
                ReleaseEvidenceProbeReports.Write(
                    "engine-npr-golden",
                    "windows-d3d12-warp",
                    new Dictionary<string, double>
                    {
                        ["pixelRmse"] = Math.Max(restMetrics.RootMeanSquareError, turnMetrics.RootMeanSquareError),
                        ["pixelSsim"] = Math.Min(restMetrics.StructuralSimilarity, turnMetrics.StructuralSimilarity)
                    },
                    new Dictionary<string, string>
                    {
                        ["restRmse"] = restMetrics.RootMeanSquareError.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
                        ["restSsim"] = restMetrics.StructuralSimilarity.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
                        ["turnRmse"] = turnMetrics.RootMeanSquareError.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
                        ["turnSsim"] = turnMetrics.StructuralSimilarity.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
                        ["toleranceRmse"] = MaxRootMeanSquareError.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
                        ["toleranceSsim"] = MinStructuralSimilarity.ToString("R", System.Globalization.CultureInfo.InvariantCulture)
                    });
            }

            void AddPart(AibouMesh mesh, AibouMaterial material)
            {
                AssetHandle<AibouMaterial> handle = content.RegisterMaterial(material);
                MaterialInstance instance = materials.Resolve(handle, material);
                instance.ThresholdShadows = true;
                instance.ToonLocalLights = true;
                renderer.Scene.AddInstance(content.RegisterMesh(mesh), handle, Matrix4x4.Identity, deformation: pose);
            }
        }
    }

    private static GameTestFrameCapture Capture(IAibouHost host, IRHIDevice device)
    {
        // Shadows, skinning, and history settle in two frames; four keeps margin without temporal effects enabled.
        host.RunFrames(4);
        byte[] pixels = new byte[RenderSize * RenderSize * 4];
        Assert.True(device.TryReadbackTexture2D(device.GetBackBufferTexture(), pixels, out uint width, out uint height));
        Assert.Equal(RenderSize, width);
        Assert.Equal(RenderSize, height);
        return GameTestSupersampleResolver.Downsample(new GameTestFrameCapture(width, height, pixels), Supersample);
    }

    private static string GoldenPath(string name, [CallerFilePath] string source = "") =>
        Path.Combine(Path.GetDirectoryName(source)!, "Goldens", name);

    private static string ArtifactDirectory() =>
        Environment.GetEnvironmentVariable("AIBOU_TEST_ARTIFACTS") is { Length: > 0 } root
            ? Path.Combine(root, "golden")
            : Path.Combine(AppContext.BaseDirectory, "artifacts", "golden");
}
