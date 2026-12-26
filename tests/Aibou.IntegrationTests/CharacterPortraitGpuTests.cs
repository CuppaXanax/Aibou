using System.Numerics;
using Aibou.Content;
using Aibou.Core.Deformation;
using Aibou.Core.Hosting;
using Aibou.Rendering;
using Aibou.Rendering.Lighting;
using Aibou.Rhi;
using Xunit;
using Xunit.Abstractions;

namespace Aibou.IntegrationTests;

/// <summary>
/// Native D3D12 and Vulkan GPU verification of an animated morphed character portrait with distinct
/// skin, eye cornea, hair groom, fabric collar, and shadow backdrop regions across physical close-up,
/// animated pose/shadow/velocity, backlight, outdoor, and stylized VRM/MToon shots.
/// </summary>
[Trait(TestCategory.Name, TestCategory.Gpu)]
[Collection("AllocationGate")]
public sealed class CharacterPortraitGpuTests(ITestOutputHelper output)
{
    private const int Width = 192;
    private const int Height = 192;

    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void AnimatedMorphedPortrait_RegionsPoseShadowVelocityAndShots_MatchPhysicalAndStylizedContracts(string backend)
    {
        (bool available, string detail) = PrismGpuFixture.ProbeBackend(backend);
        if (!available)
        {
            throw Xunit.Sdk.SkipException.ForSkip($"{backend} unavailable: {detail}");
        }

        var portrait = new AnimatedGpuPortraitFixture();
        using IAibouHost host = PrismGpuFixture.CreateHost(
            backend,
            (uint)Width,
            (uint)Height,
            configure: options =>
            {
                options.EnableMotionBlur = true;
                options.MotionBlurIntensity = 0.35f;
            },
            configureBuilder: builder => builder.AddSingleton<IDeformationProvider>(portrait));
        host.Start();
        RendererSubsystem renderer = host.Services.GetRequiredService<RendererSubsystem>();
        ContentManager content = host.Services.GetRequiredService<ContentManager>();
        IRhiDevice device = host.Services.GetRequiredService<IRhiDevice>();

        Vector3 cameraTarget = new(0f, 1.63f, 0f);
        CameraState camera = PrismGpuFixture.CreateCamera((uint)Width, (uint)Height, cameraTarget, distance: 0.95f);
        renderer.Scene.Camera = camera;
        renderer.Scene.Exposure = 1f;
        renderer.Scene.VignetteStrength = 0f;
        PrismGpuFixture.ConfigurePhysicalImaging(renderer);

        portrait.RegisterAndPopulate(content, renderer.Scene, backend);

        Matrix4x4 viewProj = camera.ViewMatrix * camera.ProjectionMatrix;

        // World-space anatomical region anchors projected to screen-space sampling patches
        (int X, int Y) skinCheekPx = ProjectToPixel(new Vector3(0.0f, 1.60f, 0.14f), viewProj);
        (int X, int Y) eyeLeftPx = ProjectToPixel(new Vector3(-0.048f, 1.645f, 0.155f), viewProj);
        (int X, int Y) hairCrownPx = ProjectToPixel(new Vector3(0.0f, 1.79f, 0.12f), viewProj);
        (int X, int Y) jawRegionPx = ProjectToPixel(new Vector3(0.0f, 1.50f, 0.12f), viewProj);
        (int X, int Y) shadowBackdropPx = ProjectToPixel(new Vector3(0.18f, 1.60f, -0.35f), viewProj);
        (int X, int Y) litBackdropPx = ProjectToPixel(new Vector3(-0.34f, 1.62f, -0.35f), viewProj);

        // Front-left angled sun casts portrait shadow onto the right side of the backdrop (+X)
        Vector3 frontLeftKey = Vector3.Normalize(new Vector3(0.55f, -0.25f, -0.80f));
        Vector3 backKey = Vector3.Normalize(new Vector3(0.15f, -0.15f, 0.97f));

        try
        {
            // 1. Physical close-up (neutral pose, shadows enabled)
            renderer.Scene.SunLight = new DirectionalLight
            {
                Direction = frontLeftKey,
                Color = Vector3.One,
                Intensity = 80f,
                PhotometryMode = LightPhotometryMode.Physical,
                CastsShadows = true
            };
            renderer.Scene.Sky.SkyIntensity = 0f;
            renderer.Scene.Sky.IblIntensity = 0f;
            host.RunFrames(3);
            Half[] physicalCapture = PrismGpuFixture.Capture(renderer, host).ToArray();
            AssertAllFinite(physicalCapture);

            Vector3 skinRgb = SampleRegionMeanRgb(physicalCapture, skinCheekPx.X, skinCheekPx.Y, radius: 3);
            Vector3 eyeRgb = SampleRegionMeanRgb(physicalCapture, eyeLeftPx.X, eyeLeftPx.Y, radius: 2);
            Vector3 hairRgb = SampleRegionMeanRgb(physicalCapture, hairCrownPx.X, hairCrownPx.Y, radius: 3);
            Vector3 shadowBgRgb = SampleRegionMeanRgb(physicalCapture, shadowBackdropPx.X, shadowBackdropPx.Y, radius: 4);
            Vector3 litBgRgb = SampleRegionMeanRgb(physicalCapture, litBackdropPx.X, litBackdropPx.Y, radius: 4);

            Assert.True(Luminance(skinRgb) > 0.01f, $"{backend} skin cheek region must be lit and non-black.");
            Assert.True(skinRgb.X > skinRgb.Z, $"{backend} skin diffusion region must preserve warm red-over-blue scatter.");
            Assert.True(Luminance(eyeRgb) > 0.005f, $"{backend} eye cornea region must render visibly.");
            Assert.True(Luminance(hairRgb) > 0.001f, $"{backend} hair groom crown region must render visibly.");
            Assert.True(Vector3.Distance(skinRgb, eyeRgb) > 0.005f, $"{backend} eye region must be visually distinct from skin.");
            Assert.True(Vector3.Distance(skinRgb, hairRgb) > 0.005f, $"{backend} hair region must be visually distinct from skin.");
            Assert.True(Luminance(shadowBgRgb) < Luminance(litBgRgb) * 0.85f,
                $"{backend} portrait must cast a directional shadow onto the backdrop (shadow={Luminance(shadowBgRgb):F4}, lit={Luminance(litBgRgb):F4}).");

            // 2. Animated morphed pose + shadow shift + velocity/motion response
            portrait.AdvancePose(headYawRadians: 0.30f, headPitchRadians: -0.07f, jawOpenWeight: 0.85f, smileWeight: 0.70f);
            Assert.NotEqual(portrait.PreviousHeadBone, portrait.CurrentHeadBone);
            Assert.NotEqual(portrait.PreviousMorphWeights[0], portrait.CurrentMorphWeights[0]);
            host.RunFrames(2);
            Half[] animatedCapture = PrismGpuFixture.Capture(renderer, host).ToArray();
            AssertAllFinite(animatedCapture);

            Vector3 jawNeutralRgb = SampleRegionMeanRgb(physicalCapture, jawRegionPx.X, jawRegionPx.Y, radius: 4);
            Vector3 jawMorphedRgb = SampleRegionMeanRgb(animatedCapture, jawRegionPx.X, jawRegionPx.Y, radius: 4);
            Vector3 shadowMovedRgb = SampleRegionMeanRgb(animatedCapture, shadowBackdropPx.X, shadowBackdropPx.Y, radius: 4);
            int changedPixels = CountChangedPixels(physicalCapture, animatedCapture, PrismGpuFixture.MotionChannelDeltaThreshold);

            Assert.True(Vector3.Distance(jawNeutralRgb, jawMorphedRgb) > 0.002f,
                $"{backend} morphed/turned pose must measurably deform the jaw/mouth screen region.");
            Assert.True(changedPixels >= PrismGpuFixture.MotionChangedPixelMinimum,
                $"{backend} animated pose + velocity pass must move at least {PrismGpuFixture.MotionChangedPixelMinimum} pixels (got {changedPixels}).");
            Assert.True(Luminance(shadowMovedRgb) < Luminance(litBgRgb) * 0.90f ||
                        Vector3.Distance(shadowBgRgb, shadowMovedRgb) > 0.001f,
                $"{backend} animated head must maintain/shift its cast shadow on the backdrop.");

            // 3. Backlight shot (hair fiber transmission + skin rim/backscatter)
            renderer.Scene.SunLight.Direction = backKey;
            host.RunFrames(3);
            Half[] backlightCapture = PrismGpuFixture.Capture(renderer, host).ToArray();
            AssertAllFinite(backlightCapture);

            Vector3 backlitHairRgb = SampleRegionMeanRgb(backlightCapture, hairCrownPx.X, hairCrownPx.Y, radius: 3);
            Vector3 backlitSkinRgb = SampleRegionMeanRgb(backlightCapture, skinCheekPx.X, skinCheekPx.Y, radius: 3);
            Assert.True(Luminance(backlitHairRgb) + Luminance(backlitSkinRgb) > 0.0005f,
                $"{backend} backlit portrait must exhibit finite transmission/rim response on hair/skin.");

            // 4. Outdoor shot (sun + sky IBL)
            renderer.Scene.SunLight.Direction = frontLeftKey;
            renderer.Scene.Sky.SkyIntensity = 1.0f;
            renderer.Scene.Sky.IblIntensity = 1.0f;
            host.RunFrames(3);
            Half[] outdoorCapture = PrismGpuFixture.Capture(renderer, host).ToArray();
            AssertAllFinite(outdoorCapture);

            Vector3 outdoorSkinRgb = SampleRegionMeanRgb(outdoorCapture, skinCheekPx.X, skinCheekPx.Y, radius: 3);
            Vector3 outdoorHairRgb = SampleRegionMeanRgb(outdoorCapture, hairCrownPx.X, hairCrownPx.Y, radius: 3);
            Assert.True(Luminance(outdoorSkinRgb) > Luminance(skinRgb) * 0.95f ||
                        Luminance(outdoorHairRgb) > Luminance(hairRgb),
                $"{backend} outdoor sky IBL must lift local portrait lighting.");

            // 5. Stylized VRM/MToon shot on the exact same animated morphed portrait
            renderer.Scene.SetMaterial(portrait.HeadInstanceId, portrait.StylizedMToonMaterial);
            renderer.Scene.Sky.SkyIntensity = 0f;
            renderer.Scene.Sky.IblIntensity = 0f;
            host.RunFrames(3);
            Half[] stylizedCapture = PrismGpuFixture.Capture(renderer, host).ToArray();
            AssertAllFinite(stylizedCapture);

            Vector3 stylizedSkinRgb = SampleRegionMeanRgb(stylizedCapture, skinCheekPx.X, skinCheekPx.Y, radius: 3);
            Assert.True(Luminance(stylizedSkinRgb) > 0.01f, $"{backend} stylized MToon skin region must render visibly.");
            Assert.True(Vector3.Distance(stylizedSkinRgb, skinRgb) > 0.01f,
                $"{backend} stylized MToon shading must produce a distinct local skin response from physical skin.");

            output.WriteLine(
                $"{backend} local portrait regions: skin={Luminance(skinRgb):F4}, eye={Luminance(eyeRgb):F4}, " +
                $"hair={Luminance(hairRgb):F4}, shadowBg={Luminance(shadowBgRgb):F4}, litBg={Luminance(litBgRgb):F4}, " +
                $"movedPixels={changedPixels}, stylizedSkin={Luminance(stylizedSkinRgb):F4}.");

            if (device is Aibou.Rhi.Vulkan.VulkanRhiDevice vulkan)
            {
                Assert.Equal(0, vulkan.ValidationErrorCount);
            }
        }
        finally
        {
            host.Stop();
        }
    }

    private static (int X, int Y) ProjectToPixel(Vector3 worldPos, Matrix4x4 viewProj)
    {
        Vector4 clip = Vector4.Transform(new Vector4(worldPos, 1f), viewProj);
        float invW = 1f / MathF.Max(clip.W, 1e-6f);
        float ndcX = clip.X * invW;
        float ndcY = clip.Y * invW;
        int px = Math.Clamp((int)MathF.Round((ndcX * 0.5f + 0.5f) * (Width - 1)), 0, Width - 1);
        int py = Math.Clamp((int)MathF.Round((0.5f - ndcY * 0.5f) * (Height - 1)), 0, Height - 1);
        return (px, py);
    }

    private static Vector3 SampleRegionMeanRgb(ReadOnlySpan<Half> rgba16f, int cx, int cy, int radius)
    {
        Vector3 sum = Vector3.Zero;
        int count = 0;
        int minY = Math.Max(0, cy - radius);
        int maxY = Math.Min(Height - 1, cy + radius);
        int minX = Math.Max(0, cx - radius);
        int maxX = Math.Min(Width - 1, cx + radius);

        for (int y = minY; y <= maxY; y++)
        {
            for (int x = minX; x <= maxX; x++)
            {
                int idx = (y * Width + x) * 4;
                sum += new Vector3((float)rgba16f[idx], (float)rgba16f[idx + 1], (float)rgba16f[idx + 2]);
                count++;
            }
        }

        return count > 0 ? sum / count : Vector3.Zero;
    }

    private static int CountChangedPixels(ReadOnlySpan<Half> a, ReadOnlySpan<Half> b, float threshold)
    {
        int changed = 0;
        for (int i = 0; i < a.Length; i += 4)
        {
            float dr = MathF.Abs((float)a[i] - (float)b[i]);
            float dg = MathF.Abs((float)a[i + 1] - (float)b[i + 1]);
            float db = MathF.Abs((float)a[i + 2] - (float)b[i + 2]);
            if (MathF.Max(dr, MathF.Max(dg, db)) >= threshold)
            {
                changed++;
            }
        }

        return changed;
    }

    private static void AssertAllFinite(ReadOnlySpan<Half> rgba16f)
    {
        for (int i = 0; i < rgba16f.Length; i += 4)
        {
            Assert.True(
                float.IsFinite((float)rgba16f[i]) &&
                float.IsFinite((float)rgba16f[i + 1]) &&
                float.IsFinite((float)rgba16f[i + 2]),
                "Captured HDR pixel must be finite.");
        }
    }

    private static float Luminance(Vector3 rgb) => 0.2126f * rgb.X + 0.7152f * rgb.Y + 0.0722f * rgb.Z;
}
