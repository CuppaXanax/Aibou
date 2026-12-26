using System.Numerics;
using Aibou.Content;
using Aibou.Core.Deformation;
using Aibou.Core.Hosting;
using Aibou.Rendering;
using Aibou.Rendering.Lighting;
using Aibou.Rendering.RenderGraph;
using Aibou.Rhi;
using Xunit;
using Xunit.Abstractions;

namespace Aibou.IntegrationTests;

/// <summary>
/// Native D3D12 and Vulkan GPU verification of an animated morphed character portrait with distinct
/// skin, eye cornea, hair groom, fabric collar, and shadow backdrop regions across physical close-up,
/// direct MotionVectors attachment readback (animated vs stationary controls), directional shadow
/// enabled vs disabled controls, backlight, outdoor, and stylized VRM/MToon silhouette outline shots.
/// </summary>
[Trait(TestCategory.Name, TestCategory.Gpu)]
[Collection("AllocationGate")]
public sealed class CharacterPortraitGpuTests(ITestOutputHelper output)
{
    private const int Width = 192;
    private const int Height = 192;
    private const float StationaryMotionMax = 0.002f;

    private sealed class MotionVectorCapturePass : IRenderPass
    {
        private RenderGraphResourceId _motionVectors;

        public string Name => "CharacterPortraitMotionVectorCapturePass";
        public RenderPassStage Stage => RenderPassStage.PostProcess;
        public int Order => 100;
        public RhiTextureHandle Texture { get; private set; }

        public void Setup(RenderGraphBuilder builder)
        {
            _motionVectors = builder.FindTexture("MotionVectors");
            Assert.True(_motionVectors.IsValid, "The standard geometry pass must provide MotionVectors.");
            builder.RequireTextureUsage(_motionVectors, RhiTextureUsage.CopySrc);
            builder.UseTexture(_motionVectors, RhiResourceState.ShaderResource);
        }

        public void Execute(RenderGraphContext context) => Texture = context.GetTexture(_motionVectors);
    }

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
        var motionProbe = new MotionVectorCapturePass();
        using IAibouHost host = PrismGpuFixture.CreateHost(
            backend,
            (uint)Width,
            (uint)Height,
            configure: options =>
            {
                options.EnableMotionBlur = false;
            },
            configureBuilder: builder => builder
                .AddSingleton<IDeformationProvider>(portrait)
                .AddSingleton<IRenderPass>(motionProbe));
        host.Start();
        RendererSubsystem renderer = host.Services.GetRequiredService<RendererSubsystem>();
        ContentManager content = host.Services.GetRequiredService<ContentManager>();
        IRhiDevice device = host.Services.GetRequiredService<IRhiDevice>();

        Assert.Contains(renderer.RenderGraphPasses, pass => pass.Name == "ShadowMapPass");
        Assert.Contains(renderer.RenderGraphPasses, pass => pass.Name == "OutlinePass");

        Vector3 cameraTarget = new(0f, 1.63f, 0f);
        CameraState camera = PrismGpuFixture.CreateCamera((uint)Width, (uint)Height, cameraTarget, distance: 0.95f);
        renderer.Scene.Camera = camera;
        renderer.Scene.Exposure = 1f;
        renderer.Scene.VignetteStrength = 0f;
        PrismGpuFixture.ConfigurePhysicalImaging(renderer);

        portrait.RegisterAndPopulate(content, renderer.Scene, backend);

        Matrix4x4 viewProj = camera.ViewMatrix * camera.ProjectionMatrix;

        // World-space anatomical region anchors projected to screen-space sampling patches
        Vector3 skinCheekRestWorld = new(0.0f, 1.60f, 0.14f);
        Vector3 hairCrownRestWorld = new(0.0f, 1.79f, 0.12f);
        Vector3 jawRestWorld = new(0.0f, 1.50f, 0.12f);
        (int X, int Y) skinCheekPx = ProjectToPixel(skinCheekRestWorld, viewProj);
        (int X, int Y) eyeLeftPx = ProjectToPixel(new Vector3(-0.048f, 1.645f, 0.155f), viewProj);
        (int X, int Y) hairCrownPx = ProjectToPixel(hairCrownRestWorld, viewProj);
        (int X, int Y) jawRegionPx = ProjectToPixel(jawRestWorld, viewProj);
        (int X, int Y) shadowBackdropPx = ProjectToPixel(new Vector3(0.18f, 1.60f, -0.35f), viewProj);
        (int X, int Y) litBackdropPx = ProjectToPixel(new Vector3(-0.34f, 1.62f, -0.35f), viewProj);

        // Front-left angled sun casts portrait shadow onto the right side of the backdrop (+X)
        Vector3 frontLeftKey = Vector3.Normalize(new Vector3(0.55f, -0.25f, -0.80f));
        Vector3 backKey = Vector3.Normalize(new Vector3(0.15f, -0.15f, 0.97f));
        byte[] motionBytes = new byte[Width * Height * 4];

        try
        {
            // 1. Physical close-up (neutral stationary pose, shadows enabled) + unshadowed control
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

            // Stationary neutral control: direct MotionVectors attachment readback must be ~0 everywhere
            ReadMotionVectors(device, motionProbe, motionBytes);
            Vector2 stationaryCheekMv = SampleMotionMean(motionBytes, skinCheekPx.X, skinCheekPx.Y, radius: 2);
            Vector2 stationaryHairMv = SampleMotionMean(motionBytes, hairCrownPx.X, hairCrownPx.Y, radius: 2);
            Vector2 stationaryBackdropMv = SampleMotionMean(motionBytes, litBackdropPx.X, litBackdropPx.Y, radius: 3);
            AssertMotionFinite(stationaryCheekMv);
            AssertMotionFinite(stationaryHairMv);
            AssertMotionFinite(stationaryBackdropMv);
            Assert.True(stationaryCheekMv.Length() < StationaryMotionMax,
                $"{backend} stationary neutral cheek motion vector must be near zero (got {stationaryCheekMv}).");
            Assert.True(stationaryHairMv.Length() < StationaryMotionMax,
                $"{backend} stationary neutral hair motion vector must be near zero (got {stationaryHairMv}).");
            Assert.True(stationaryBackdropMv.Length() < StationaryMotionMax,
                $"{backend} stationary neutral backdrop motion vector must be near zero (got {stationaryBackdropMv}).");

            // Shadow-disabled control on identical neutral pose: shadow assertion must fail if shadows are disabled
            renderer.Scene.SunLight.CastsShadows = false;
            host.RunFrames(2);
            Half[] unshadowedCapture = PrismGpuFixture.Capture(renderer, host).ToArray();
            AssertAllFinite(unshadowedCapture);
            renderer.Scene.SunLight.CastsShadows = true;

            Vector3 skinRgb = SampleRegionMeanRgb(physicalCapture, skinCheekPx.X, skinCheekPx.Y, radius: 3);
            Vector3 eyeRgb = SampleRegionMeanRgb(physicalCapture, eyeLeftPx.X, eyeLeftPx.Y, radius: 2);
            Vector3 hairRgb = SampleRegionMeanRgb(physicalCapture, hairCrownPx.X, hairCrownPx.Y, radius: 3);
            Vector3 shadowBgRgb = SampleRegionMeanRgb(physicalCapture, shadowBackdropPx.X, shadowBackdropPx.Y, radius: 4);
            Vector3 litBgRgb = SampleRegionMeanRgb(physicalCapture, litBackdropPx.X, litBackdropPx.Y, radius: 4);
            Vector3 shadowBgUnshadowedRgb = SampleRegionMeanRgb(unshadowedCapture, shadowBackdropPx.X, shadowBackdropPx.Y, radius: 4);
            Vector3 litBgUnshadowedRgb = SampleRegionMeanRgb(unshadowedCapture, litBackdropPx.X, litBackdropPx.Y, radius: 4);

            Assert.True(Luminance(skinRgb) > 0.01f, $"{backend} skin cheek region must be lit and non-black.");
            Assert.True(skinRgb.X > skinRgb.Z, $"{backend} skin diffusion region must preserve warm red-over-blue scatter.");
            Assert.True(Luminance(eyeRgb) > 0.005f, $"{backend} eye cornea region must render visibly.");
            Assert.True(Luminance(hairRgb) > 0.001f, $"{backend} hair groom crown region must render visibly.");
            Assert.True(Vector3.Distance(skinRgb, eyeRgb) > 0.005f, $"{backend} eye region must be visually distinct from skin.");
            Assert.True(Vector3.Distance(skinRgb, hairRgb) > 0.005f, $"{backend} hair region must be visually distinct from skin.");
            Assert.True(Luminance(shadowBgRgb) < Luminance(litBgRgb) * 0.85f,
                $"{backend} portrait must cast a directional shadow onto the backdrop (shadow={Luminance(shadowBgRgb):F4}, lit={Luminance(litBgRgb):F4}).");
            Assert.True(Luminance(shadowBgRgb) < Luminance(shadowBgUnshadowedRgb) * 0.80f,
                $"{backend} shadowed backdrop must darken relative to CastsShadows=false control (shadowed={Luminance(shadowBgRgb):F4}, unshadowed={Luminance(shadowBgUnshadowedRgb):F4}).");
            Assert.True(MathF.Abs(Luminance(litBgRgb) - Luminance(litBgUnshadowedRgb)) <= Luminance(litBgUnshadowedRgb) * 0.15f + 0.005f,
                $"{backend} unoccluded lit backdrop must remain stable between shadowed and unshadowed controls.");

            // 2. Animated morphed pose + direct MotionVectors attachment verification + shadow verification
            portrait.AdvancePose(headYawRadians: 0.30f, headPitchRadians: -0.07f, jawOpenWeight: 0.85f, smileWeight: 0.70f);
            Assert.NotEqual(portrait.PreviousHeadBone, portrait.CurrentHeadBone);
            Assert.NotEqual(portrait.PreviousMorphWeights[0], portrait.CurrentMorphWeights[0]);
            host.RunFrames(1);

            ReadMotionVectors(device, motionProbe, motionBytes);
            Vector3 cheekCurrentWorld = Vector3.Transform(skinCheekRestWorld, portrait.CurrentHeadBone);
            Vector3 hairCurrentWorld = Vector3.Transform(hairCrownRestWorld, portrait.CurrentHeadBone);
            Vector3 jawCurrentWorld = Vector3.Transform(jawRestWorld, portrait.CurrentHeadBone);
            (int X, int Y) cheekCurrentPx = ProjectToPixel(cheekCurrentWorld, viewProj);
            (int X, int Y) hairCurrentPx = ProjectToPixel(hairCurrentWorld, viewProj);
            (int X, int Y) jawCurrentPx = ProjectToPixel(jawCurrentWorld, viewProj);

            Vector2 expectedCheekMv = ComputeExpectedMotionVector(
                skinCheekRestWorld, portrait.PreviousHeadBone, portrait.CurrentHeadBone, viewProj);
            Vector2 actualCheekMv = SampleMotionMean(motionBytes, cheekCurrentPx.X, cheekCurrentPx.Y, radius: 2);
            Vector2 actualHairMv = SampleMotionMean(motionBytes, hairCurrentPx.X, hairCurrentPx.Y, radius: 2);
            Vector2 actualJawMv = SampleMotionMean(motionBytes, jawCurrentPx.X, jawCurrentPx.Y, radius: 2);
            Vector2 animatedBackdropMv = SampleMotionMean(motionBytes, litBackdropPx.X, litBackdropPx.Y, radius: 3);

            AssertMotionFinite(actualCheekMv);
            AssertMotionFinite(actualHairMv);
            AssertMotionFinite(actualJawMv);
            AssertMotionFinite(animatedBackdropMv);

            Assert.True(expectedCheekMv.Length() > 0.015f,
                $"Expected analytical cheek motion vector must be non-trivial (got {expectedCheekMv}).");
            Assert.True(actualCheekMv.Length() > 0.01f && actualCheekMv.Length() > stationaryCheekMv.Length() + 0.01f,
                $"{backend} animated head cheek MotionVectors attachment must be non-zero (actual={actualCheekMv}, stationary={stationaryCheekMv}).");
            float directionCosine = Vector2.Dot(Vector2.Normalize(actualCheekMv), Vector2.Normalize(expectedCheekMv));
            Assert.True(directionCosine > 0.90f,
                $"{backend} animated cheek motion vector direction must align with projected bone motion (cos={directionCosine:F3}, actual={actualCheekMv}, expected={expectedCheekMv}).");
            Assert.True(MathF.Abs(actualCheekMv.X - expectedCheekMv.X) < 0.015f &&
                        MathF.Abs(actualCheekMv.Y - expectedCheekMv.Y) < 0.015f,
                $"{backend} animated cheek motion vector magnitude must match analytical projection (actual={actualCheekMv}, expected={expectedCheekMv}).");
            Assert.True(actualHairMv.Length() > 0.005f,
                $"{backend} animated hair groom MotionVectors attachment must be non-zero (got {actualHairMv}).");
            Assert.True(actualJawMv.Length() > 0.005f,
                $"{backend} animated morphed jaw MotionVectors attachment must be non-zero (got {actualJawMv}).");
            Assert.True(animatedBackdropMv.Length() < StationaryMotionMax,
                $"{backend} static backdrop MotionVectors attachment must remain zero during portrait animation (got {animatedBackdropMv}).");

            Half[] animatedCapture = PrismGpuFixture.Capture(renderer, host).ToArray();
            AssertAllFinite(animatedCapture);

            Vector3 jawNeutralRgb = SampleRegionMeanRgb(physicalCapture, jawRegionPx.X, jawRegionPx.Y, radius: 4);
            Vector3 jawMorphedRgb = SampleRegionMeanRgb(animatedCapture, jawRegionPx.X, jawRegionPx.Y, radius: 4);
            Vector3 shadowMovedRgb = SampleRegionMeanRgb(animatedCapture, shadowBackdropPx.X, shadowBackdropPx.Y, radius: 4);

            Assert.True(Vector3.Distance(jawNeutralRgb, jawMorphedRgb) > 0.002f,
                $"{backend} morphed/turned pose must measurably deform the jaw/mouth screen region.");
            Assert.True(Luminance(shadowMovedRgb) < Luminance(shadowBgUnshadowedRgb) * 0.85f,
                $"{backend} animated head must actively cast a directional shadow relative to the unshadowed control (shadowMoved={Luminance(shadowMovedRgb):F4}, unshadowed={Luminance(shadowBgUnshadowedRgb):F4}).");

            // Stationary posed control: holding the pose must return MotionVectors back to ~0
            portrait.HoldCurrentPose();
            host.RunFrames(1);
            ReadMotionVectors(device, motionProbe, motionBytes);
            Vector2 heldCheekMv = SampleMotionMean(motionBytes, cheekCurrentPx.X, cheekCurrentPx.Y, radius: 2);
            AssertMotionFinite(heldCheekMv);
            Assert.True(heldCheekMv.Length() < StationaryMotionMax,
                $"{backend} stationary posed control must return cheek MotionVectors to near zero (got {heldCheekMv}).");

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

            // 5. Stylized VRM/MToon shot + silhouette outline enabled vs disabled control
            renderer.Scene.SetMaterial(portrait.HeadInstanceId, portrait.StylizedMToonMaterial);
            renderer.Scene.Sky.SkyIntensity = 0f;
            renderer.Scene.Sky.IblIntensity = 0f;
            host.RunFrames(3);
            Half[] stylizedCapture = PrismGpuFixture.Capture(renderer, host).ToArray();
            AssertAllFinite(stylizedCapture);

            renderer.Scene.SetMaterial(portrait.HeadInstanceId, portrait.StylizedMToonNoOutlineMaterial);
            host.RunFrames(2);
            Half[] stylizedNoOutlineCapture = PrismGpuFixture.Capture(renderer, host).ToArray();
            AssertAllFinite(stylizedNoOutlineCapture);

            Vector3 stylizedSkinRgb = SampleRegionMeanRgb(stylizedCapture, cheekCurrentPx.X, cheekCurrentPx.Y, radius: 3);
            Assert.True(Luminance(stylizedSkinRgb) > 0.01f, $"{backend} stylized MToon skin region must render visibly.");
            Assert.True(Vector3.Distance(stylizedSkinRgb, skinRgb) > 0.01f,
                $"{backend} stylized MToon shading must produce a distinct local skin response from physical skin.");

            int silhouetteOutlinePixels = CountSilhouetteOutlineDarkenedPixels(
                stylizedCapture,
                stylizedNoOutlineCapture,
                minX: Math.Min(litBackdropPx.X, cheekCurrentPx.X),
                maxX: Math.Max(shadowBackdropPx.X, cheekCurrentPx.X),
                minY: Math.Max(0, cheekCurrentPx.Y - 24),
                maxY: Math.Min(Height - 1, cheekCurrentPx.Y + 24),
                minLuminanceDrop: 0.02f);
            Assert.True(silhouetteOutlinePixels >= 8,
                $"{backend} stylized MToon OutlinePass silhouette must darken at least 8 rim pixels vs OutlineWidth=0 control (got {silhouetteOutlinePixels}).");

            output.WriteLine(
                $"{backend} portrait: skin={Luminance(skinRgb):F4}, eye={Luminance(eyeRgb):F4}, hair={Luminance(hairRgb):F4}, " +
                $"shadowBg={Luminance(shadowBgRgb):F4} (unshadowed={Luminance(shadowBgUnshadowedRgb):F4}), " +
                $"cheekMv={actualCheekMv} (expected={expectedCheekMv}, stationary={stationaryCheekMv}, held={heldCheekMv}, bg={animatedBackdropMv}), " +
                $"outlineRimPixels={silhouetteOutlinePixels}.");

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

    private static void ReadMotionVectors(IRhiDevice device, MotionVectorCapturePass probe, byte[] destination)
    {
        Assert.True(probe.Texture.IsValid, "MotionVectorCapturePass did not capture the MotionVectors attachment.");
        Assert.True(
            device.TryReadbackTexture2D(probe.Texture, destination, out uint motionWidth, out uint motionHeight),
            "Failed to read back MotionVectors R16G16_Float attachment.");
        Assert.Equal((uint)Width, motionWidth);
        Assert.Equal((uint)Height, motionHeight);
    }

    private static Vector2 ComputeExpectedMotionVector(
        Vector3 restLocalPos,
        Matrix4x4 previousBone,
        Matrix4x4 currentBone,
        Matrix4x4 viewProj)
    {
        Vector3 prevWorld = Vector3.Transform(restLocalPos, previousBone);
        Vector3 currWorld = Vector3.Transform(restLocalPos, currentBone);
        Vector4 prevClip = Vector4.Transform(new Vector4(prevWorld, 1f), viewProj);
        Vector4 currClip = Vector4.Transform(new Vector4(currWorld, 1f), viewProj);
        Vector2 prevNdc = new(prevClip.X / MathF.Max(MathF.Abs(prevClip.W), 1e-4f),
                              prevClip.Y / MathF.Max(MathF.Abs(prevClip.W), 1e-4f));
        Vector2 currNdc = new(currClip.X / MathF.Max(MathF.Abs(currClip.W), 1e-4f),
                              currClip.Y / MathF.Max(MathF.Abs(currClip.W), 1e-4f));
        return (currNdc - prevNdc) * 0.5f;
    }

    private static Vector2 SampleMotionMean(ReadOnlySpan<byte> rg16fBytes, int cx, int cy, int radius)
    {
        Vector2 sum = Vector2.Zero;
        int count = 0;
        int minY = Math.Max(0, cy - radius);
        int maxY = Math.Min(Height - 1, cy + radius);
        int minX = Math.Max(0, cx - radius);
        int maxX = Math.Min(Width - 1, cx + radius);

        for (int y = minY; y <= maxY; y++)
        {
            for (int x = minX; x <= maxX; x++)
            {
                int offset = (y * Width + x) * 4;
                float mx = (float)BitConverter.ToHalf(rg16fBytes.Slice(offset, 2));
                float my = (float)BitConverter.ToHalf(rg16fBytes.Slice(offset + 2, 2));
                sum += new Vector2(mx, my);
                count++;
            }
        }

        return count > 0 ? sum / count : Vector2.Zero;
    }

    private static int CountSilhouetteOutlineDarkenedPixels(
        ReadOnlySpan<Half> withOutline,
        ReadOnlySpan<Half> withoutOutline,
        int minX,
        int maxX,
        int minY,
        int maxY,
        float minLuminanceDrop)
    {
        int count = 0;
        for (int y = minY; y <= maxY; y++)
        {
            for (int x = minX; x <= maxX; x++)
            {
                int idx = (y * Width + x) * 4;
                float lumWith = Luminance(new Vector3((float)withOutline[idx], (float)withOutline[idx + 1], (float)withOutline[idx + 2]));
                float lumWithout = Luminance(new Vector3((float)withoutOutline[idx], (float)withoutOutline[idx + 1], (float)withoutOutline[idx + 2]));
                if (lumWithout - lumWith >= minLuminanceDrop)
                {
                    count++;
                }
            }
        }

        return count;
    }

    private static void AssertMotionFinite(Vector2 mv)
    {
        Assert.True(float.IsFinite(mv.X) && float.IsFinite(mv.Y), $"Motion vector must be finite (got {mv}).");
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
