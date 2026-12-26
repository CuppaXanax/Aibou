using System.Diagnostics;
using System.Numerics;
using Aibou.Cinematics.Movie;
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
        Vector3 hairCrownRestWorld = new(0.0f, 1.75f, 0.115f);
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

            Vector3 backlitHairRgb = SampleRegionMeanRgb(backlightCapture, hairCurrentPx.X, hairCurrentPx.Y, radius: 3);
            Vector3 backlitSkinRgb = SampleRegionMeanRgb(backlightCapture, cheekCurrentPx.X, cheekCurrentPx.Y, radius: 3);
            Assert.True(Luminance(backlitHairRgb) + Luminance(backlitSkinRgb) > 0.0005f,
                $"{backend} backlit portrait must exhibit finite transmission/rim response on hair/skin.");

            // 4. Outdoor shot (sun + sky IBL)
            renderer.Scene.SunLight.Direction = frontLeftKey;
            renderer.Scene.Sky.SkyIntensity = 1.0f;
            renderer.Scene.Sky.IblIntensity = 1.0f;
            host.RunFrames(3);
            Half[] outdoorCapture = PrismGpuFixture.Capture(renderer, host).ToArray();
            AssertAllFinite(outdoorCapture);

            Vector3 outdoorSkinRgb = SampleRegionMeanRgb(outdoorCapture, cheekCurrentPx.X, cheekCurrentPx.Y, radius: 3);
            Vector3 outdoorHairRgb = SampleRegionMeanRgb(outdoorCapture, hairCurrentPx.X, hairCurrentPx.Y, radius: 3);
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

            // 6. Steady animated GPU/CPU p95, allocation, and memory metrics (physical animated portrait)
            renderer.Scene.SetMaterial(portrait.HeadInstanceId, portrait.PhysicalSkinMaterial);
            renderer.Scene.SunLight.Direction = frontLeftKey;
            renderer.Scene.SunLight.CastsShadows = true;
            renderer.Scene.Sky.SkyIntensity = 0f;
            renderer.Scene.Sky.IblIntensity = 0f;

            SteadyAnimatedMetrics perf = MeasureSteadyAnimatedMetrics(host, renderer, device, portrait);
            string metricsSummary =
                $"{backend} steady-animated (30f): cpuP95={perf.CpuP95Ms:F3} ms, cpuMean={perf.CpuMeanMs:F3} ms, " +
                $"gpuP95={(perf.HasGpuTimings ? $"{perf.GpuP95Ms:F3} ms" : "n/a")} (samples={perf.GpuSampleCount}), " +
                $"allocTotal={perf.TotalAllocatedBytes} B, allocMaxFrame={perf.MaxFrameAllocatedBytes} B, " +
                $"gpuResident={perf.GpuAssetResidentBytes} B ({perf.GpuAssetResidentResources} res), " +
                $"gcHeap={perf.GcHeapBytes} B, workingSet={perf.WorkingSetBytes} B, " +
                $"drawCalls={perf.DrawCallsLastFrame}, pipelineMisses={perf.SteadyPipelineMisses}.";

            output.WriteLine(
                $"{backend} portrait: skin={Luminance(skinRgb):F4}, eye={Luminance(eyeRgb):F4}, hair={Luminance(hairRgb):F4}, " +
                $"shadowBg={Luminance(shadowBgRgb):F4} (unshadowed={Luminance(shadowBgUnshadowedRgb):F4}), " +
                $"cheekMv={actualCheekMv} (expected={expectedCheekMv}, stationary={stationaryCheekMv}, held={heldCheekMv}, bg={animatedBackdropMv}), " +
                $"outlineRimPixels={silhouetteOutlinePixels}.");
            output.WriteLine(metricsSummary);
            Assert.Equal(0L, perf.TotalAllocatedBytes);
            Assert.Equal(0L, perf.SteadyPipelineMisses);

            // 7. Opt-in labeled multi-shot PNG contact sheet via AIBOU_CREATIVE_CAPTURES (consistent exposure)
            string? captureDir = Environment.GetEnvironmentVariable("AIBOU_CREATIVE_CAPTURES");
            if (!string.IsNullOrWhiteSpace(captureDir))
            {
                Directory.CreateDirectory(captureDir);
                string sheetPath = Path.Combine(captureDir, $"character-portrait-contact-sheet-{backend}.png");
                WriteContactSheetPng(
                    sheetPath,
                    [
                        ("1 PHYSICAL CLOSEUP", physicalCapture),
                        ("2 ANIMATED MORPHED", animatedCapture),
                        ("3 BACKLIGHT", backlightCapture),
                        ("4 OUTDOOR SKY IBL", outdoorCapture),
                        ("5 STYLIZED MTOON", stylizedCapture),
                        ("6 MTOON NO OUTLINE", stylizedNoOutlineCapture)
                    ],
                    exposureScale: 0.08f);
                File.WriteAllText(
                    Path.Combine(captureDir, $"character-portrait-metrics-{backend}.txt"),
                    metricsSummary + Environment.NewLine);
                output.WriteLine($"{backend} wrote opt-in contact sheet: {sheetPath}");
            }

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

    private readonly record struct SteadyAnimatedMetrics(
        double CpuP95Ms,
        double CpuMeanMs,
        bool HasGpuTimings,
        double GpuP95Ms,
        int GpuSampleCount,
        long TotalAllocatedBytes,
        long MaxFrameAllocatedBytes,
        long GpuAssetResidentBytes,
        long GpuAssetResidentResources,
        long GcHeapBytes,
        long WorkingSetBytes,
        long DrawCallsLastFrame,
        long SteadyPipelineMisses);

    private static SteadyAnimatedMetrics MeasureSteadyAnimatedMetrics(
        IAibouHost host,
        RendererSubsystem renderer,
        IRhiDevice device,
        AnimatedGpuPortraitFixture portrait)
    {
        const int warmupFrames = 30;
        const int measuredFrames = 30;

        for (int i = 0; i < warmupFrames; i++)
        {
            StepAnimatedPose(portrait, i);
            host.RunFrames(1);
        }

        double[] cpuSamples = new double[measuredFrames];
        var gpuSamples = new List<double>(measuredFrames);
        long totalAllocatedBytes = 0;
        long maxFrameAllocatedBytes = 0;
        long steadyPipelineMisses = 0;

        for (int i = 0; i < measuredFrames; i++)
        {
            StepAnimatedPose(portrait, warmupFrames + i);
            long allocBefore = GC.GetAllocatedBytesForCurrentThread();
            long startTicks = Stopwatch.GetTimestamp();
            host.RunFrames(1);
            double elapsedMs = Stopwatch.GetElapsedTime(startTicks).TotalMilliseconds;
            long allocDelta = Math.Max(0L, GC.GetAllocatedBytesForCurrentThread() - allocBefore);

            cpuSamples[i] = elapsedMs;
            totalAllocatedBytes += allocDelta;
            if (allocDelta > maxFrameAllocatedBytes)
            {
                maxFrameAllocatedBytes = allocDelta;
            }

            double gpuMs = device.LastGpuFrameTimeMs;
            if (gpuMs <= 0d)
            {
                gpuMs = renderer.RendererMetrics.GpuFrameMilliseconds;
            }
            if (gpuMs > 0d && double.IsFinite(gpuMs))
            {
                gpuSamples.Add(gpuMs);
            }

            steadyPipelineMisses += renderer.RendererMetrics.PipelineMissesLastFrame;
        }

        double cpuMean = 0d;
        for (int i = 0; i < cpuSamples.Length; i++)
        {
            cpuMean += cpuSamples[i];
        }
        cpuMean /= cpuSamples.Length;

        double cpuP95 = ComputePercentile(cpuSamples, 0.95d);
        bool hasGpu = gpuSamples.Count > 0;
        double gpuP95 = hasGpu ? ComputePercentile(gpuSamples.ToArray(), 0.95d) : 0d;

        RendererMetrics metrics = renderer.RendererMetrics;
        return new SteadyAnimatedMetrics(
            CpuP95Ms: cpuP95,
            CpuMeanMs: cpuMean,
            HasGpuTimings: hasGpu,
            GpuP95Ms: gpuP95,
            GpuSampleCount: gpuSamples.Count,
            TotalAllocatedBytes: totalAllocatedBytes,
            MaxFrameAllocatedBytes: maxFrameAllocatedBytes,
            GpuAssetResidentBytes: metrics.GpuAssetResidentBytes,
            GpuAssetResidentResources: metrics.GpuAssetResidentResources,
            GcHeapBytes: GC.GetTotalMemory(forceFullCollection: false),
            WorkingSetBytes: Environment.WorkingSet,
            DrawCallsLastFrame: metrics.DrawCallsLastFrame,
            SteadyPipelineMisses: steadyPipelineMisses);
    }

    private static void StepAnimatedPose(AnimatedGpuPortraitFixture portrait, int frameIndex)
    {
        float phase = frameIndex * 0.16f;
        float yaw = MathF.Sin(phase) * 0.28f;
        float pitch = MathF.Cos(phase * 0.7f) * 0.06f;
        float jawOpen = 0.5f + 0.45f * MathF.Sin(phase * 1.3f);
        float smile = 0.45f + 0.40f * MathF.Cos(phase * 0.9f);
        portrait.AdvancePose(yaw, pitch, jawOpen, smile);
    }

    private static double ComputePercentile(double[] samples, double percentile)
    {
        Array.Sort(samples);
        if (samples.Length == 0)
        {
            return 0d;
        }

        int index = (int)Math.Ceiling(percentile * samples.Length) - 1;
        return samples[Math.Clamp(index, 0, samples.Length - 1)];
    }

    private static void WriteContactSheetPng(
        string outputPath,
        ReadOnlySpan<(string Label, Half[] Pixels)> tiles,
        float exposureScale)
    {
        const int cols = 3;
        int rows = (tiles.Length + cols - 1) / cols;
        const int pad = 8;
        const int labelHeight = 18;
        int cellW = Width;
        int cellH = Height + labelHeight;
        int sheetW = pad + cols * (cellW + pad);
        int sheetH = pad + rows * (cellH + pad);

        float[] rgba = new float[checked(sheetW * sheetH * 4)];
        for (int i = 0; i < rgba.Length; i += 4)
        {
            rgba[i] = 0.015f;
            rgba[i + 1] = 0.015f;
            rgba[i + 2] = 0.018f;
            rgba[i + 3] = 1f;
        }

        for (int t = 0; t < tiles.Length; t++)
        {
            int col = t % cols;
            int row = t / cols;
            int originX = pad + col * (cellW + pad);
            int originY = pad + row * (cellH + pad);

            // Label header bar
            FillRect(rgba, sheetW, sheetH, originX, originY, cellW, labelHeight, 0.04f, 0.04f, 0.05f);
            DrawLabel(rgba, sheetW, sheetH, originX + 4, originY + 5, tiles[t].Label, 0.85f, 0.88f, 0.92f);

            // Tile pixels with consistent exposure across all shots (simple Reinhard rolloff in linear before sRGB)
            Half[] src = tiles[t].Pixels;
            int imgY0 = originY + labelHeight;
            for (int y = 0; y < Height; y++)
            {
                for (int x = 0; x < Width; x++)
                {
                    int srcIdx = (y * Width + x) * 4;
                    int dstIdx = ((imgY0 + y) * sheetW + (originX + x)) * 4;
                    float r = MathF.Max(0f, (float)src[srcIdx] * exposureScale);
                    float g = MathF.Max(0f, (float)src[srcIdx + 1] * exposureScale);
                    float b = MathF.Max(0f, (float)src[srcIdx + 2] * exposureScale);
                    rgba[dstIdx] = r / (1f + r);
                    rgba[dstIdx + 1] = g / (1f + g);
                    rgba[dstIdx + 2] = b / (1f + b);
                    rgba[dstIdx + 3] = 1f;
                }
            }
        }

        using FileStream fs = File.Create(outputPath);
        MovieImageWriter.WritePng(fs, rgba, sheetW, sheetH);
    }

    private static void FillRect(float[] rgba, int w, int h, int x0, int y0, int rw, int rh, float r, float g, float b)
    {
        int xMax = Math.Min(w, x0 + rw);
        int yMax = Math.Min(h, y0 + rh);
        for (int y = Math.Max(0, y0); y < yMax; y++)
        {
            for (int x = Math.Max(0, x0); x < xMax; x++)
            {
                int idx = (y * w + x) * 4;
                rgba[idx] = r;
                rgba[idx + 1] = g;
                rgba[idx + 2] = b;
                rgba[idx + 3] = 1f;
            }
        }
    }

    private static void DrawLabel(float[] rgba, int w, int h, int x0, int y0, string text, float r, float g, float b)
    {
        int cursorX = x0;
        foreach (char raw in text.ToUpperInvariant())
        {
            ReadOnlySpan<byte> glyph = GetGlyph5x7(raw);
            for (int gy = 0; gy < 7; gy++)
            {
                int py = y0 + gy;
                if ((uint)py >= (uint)h)
                {
                    continue;
                }
                byte bits = glyph[gy];
                for (int gx = 0; gx < 5; gx++)
                {
                    if ((bits & (1 << (4 - gx))) == 0)
                    {
                        continue;
                    }
                    int px = cursorX + gx;
                    if ((uint)px >= (uint)w)
                    {
                        continue;
                    }
                    int idx = (py * w + px) * 4;
                    rgba[idx] = r;
                    rgba[idx + 1] = g;
                    rgba[idx + 2] = b;
                    rgba[idx + 3] = 1f;
                }
            }
            cursorX += 6;
        }
    }

    private static ReadOnlySpan<byte> GetGlyph5x7(char c) => c switch
    {
        '0' => [0x0E, 0x11, 0x13, 0x15, 0x19, 0x11, 0x0E],
        '1' => [0x04, 0x0C, 0x04, 0x04, 0x04, 0x04, 0x0E],
        '2' => [0x0E, 0x11, 0x01, 0x06, 0x08, 0x10, 0x1F],
        '3' => [0x0E, 0x11, 0x01, 0x06, 0x01, 0x11, 0x0E],
        '4' => [0x02, 0x06, 0x0A, 0x12, 0x1F, 0x02, 0x02],
        '5' => [0x1F, 0x10, 0x1E, 0x01, 0x01, 0x11, 0x0E],
        '6' => [0x06, 0x08, 0x10, 0x1E, 0x11, 0x11, 0x0E],
        '7' => [0x1F, 0x01, 0x02, 0x04, 0x08, 0x08, 0x08],
        '8' => [0x0E, 0x11, 0x11, 0x0E, 0x11, 0x11, 0x0E],
        '9' => [0x0E, 0x11, 0x11, 0x0F, 0x01, 0x02, 0x0C],
        'A' => [0x0E, 0x11, 0x11, 0x1F, 0x11, 0x11, 0x11],
        'B' => [0x1E, 0x11, 0x11, 0x1E, 0x11, 0x11, 0x1E],
        'C' => [0x0E, 0x11, 0x10, 0x10, 0x10, 0x11, 0x0E],
        'D' => [0x1C, 0x12, 0x11, 0x11, 0x11, 0x12, 0x1C],
        'E' => [0x1F, 0x10, 0x10, 0x1E, 0x10, 0x10, 0x1F],
        'F' => [0x1F, 0x10, 0x10, 0x1E, 0x10, 0x10, 0x10],
        'G' => [0x0E, 0x11, 0x10, 0x17, 0x11, 0x11, 0x0F],
        'H' => [0x11, 0x11, 0x11, 0x1F, 0x11, 0x11, 0x11],
        'I' => [0x0E, 0x04, 0x04, 0x04, 0x04, 0x04, 0x0E],
        'K' => [0x11, 0x12, 0x14, 0x18, 0x14, 0x12, 0x11],
        'L' => [0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x1F],
        'M' => [0x11, 0x1B, 0x15, 0x15, 0x11, 0x11, 0x11],
        'N' => [0x11, 0x19, 0x15, 0x13, 0x11, 0x11, 0x11],
        'O' => [0x0E, 0x11, 0x11, 0x11, 0x11, 0x11, 0x0E],
        'P' => [0x1E, 0x11, 0x11, 0x1E, 0x10, 0x10, 0x10],
        'R' => [0x1E, 0x11, 0x11, 0x1E, 0x14, 0x12, 0x11],
        'S' => [0x0F, 0x10, 0x10, 0x0E, 0x01, 0x01, 0x1E],
        'T' => [0x1F, 0x04, 0x04, 0x04, 0x04, 0x04, 0x04],
        'U' => [0x11, 0x11, 0x11, 0x11, 0x11, 0x11, 0x0E],
        'V' => [0x11, 0x11, 0x11, 0x11, 0x11, 0x0A, 0x04],
        'W' => [0x11, 0x11, 0x11, 0x15, 0x15, 0x1B, 0x11],
        'X' => [0x11, 0x11, 0x0A, 0x04, 0x0A, 0x11, 0x11],
        'Y' => [0x11, 0x11, 0x0A, 0x04, 0x04, 0x04, 0x04],
        'Z' => [0x1F, 0x01, 0x02, 0x04, 0x08, 0x10, 0x1F],
        _ => [0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00]
    };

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
