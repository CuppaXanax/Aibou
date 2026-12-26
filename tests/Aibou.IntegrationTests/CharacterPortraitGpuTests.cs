using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.Rendering;
using Aibou.Rendering.Lighting;
using Aibou.Rhi;
using Xunit;
using Xunit.Abstractions;

namespace Aibou.IntegrationTests;

/// <summary>
/// Native D3D12 and Vulkan GPU verification of the character portrait across physical close-up,
/// stylized VRM/MToon, backlight, and outdoor shots using the same portrait geometry and groom assets.
/// </summary>
[Trait(TestCategory.Name, TestCategory.Gpu)]
[Collection("AllocationGate")]
public sealed class CharacterPortraitGpuTests(ITestOutputHelper output)
{
    private const int Width = 128;
    private const int Height = 128;

    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void CharacterPortraitShots_PhysicalStylizedBacklightOutdoor_ProduceDistinctFiniteHdrResponses(string backend)
    {
        (bool available, string detail) = PrismGpuFixture.ProbeBackend(backend);
        if (!available)
        {
            throw Xunit.Sdk.SkipException.ForSkip($"{backend} unavailable: {detail}");
        }

        using IAibouHost host = PrismGpuFixture.CreateHost(backend, (uint)Width, (uint)Height);
        host.Start();
        RendererSubsystem renderer = host.Services.GetRequiredService<RendererSubsystem>();
        ContentManager content = host.Services.GetRequiredService<ContentManager>();
        IRhiDevice device = host.Services.GetRequiredService<IRhiDevice>();

        PrismGpuFixture.ConfigureCamera(renderer, (uint)Width, (uint)Height, distance: 2.2f);
        PrismGpuFixture.ConfigurePhysicalImaging(renderer);

        AssetHandle<AibouMesh> headMesh = content.RegisterMesh(PrismGpuFixture.CreateSphere(0.45f, rings: 32, slices: 48));
        AssetHandle<AibouMesh> groomMesh = content.RegisterMesh(GroomMeshBuilder.BuildMesh(CreatePortraitGroom()));

        AibouMaterial physicalSkin = new()
        {
            Name = $"CharacterGpuSkin-{backend}",
            Vectors = { [MaterialParameterNames.BaseColor] = new Vector4(0.76f, 0.56f, 0.45f, 1f) },
            Scalars = { [MaterialParameterNames.Roughness] = 0.40f, [MaterialParameterNames.Metallic] = 0f }
        };
        SkinDiffusionProfile.FromPreset(SkinDiffusionPreset.Caucasian).ApplyTo(physicalSkin);
        new CharacterLightControls
        {
            RimColor = new Vector3(1f, 0.92f, 0.85f),
            RimBoost = 0.35f,
            BacklightBoost = 0.45f,
            IndirectScale = 1.0f,
            ShadowTint = new Vector3(0.95f, 0.82f, 0.78f),
            ShadowTintWeight = 0.15f
        }.ApplyTo(physicalSkin);

        AibouMaterial stylizedSkin = new()
        {
            Name = $"CharacterGpuMToon-{backend}",
            ShadingModel = MaterialShadingModel.MToon,
            Vectors =
            {
                [MaterialParameterNames.BaseColor] = new Vector4(0.95f, 0.80f, 0.72f, 1f),
                [MaterialParameterNames.ShadeColor] = new Vector4(0.74f, 0.50f, 0.48f, 1f)
            },
            Scalars =
            {
                [MaterialParameterNames.ShadeShift] = -0.05f,
                [MaterialParameterNames.Toony] = 0.85f,
                [MaterialParameterNames.OutlineWidth] = 0.002f
            }
        };

        AibouMaterial hairMat = new()
        {
            Name = $"CharacterGpuHair-{backend}",
            Vectors = { [MaterialParameterNames.BaseColor] = new Vector4(0.18f, 0.12f, 0.09f, 1f) },
            Scalars = { [MaterialParameterNames.Roughness] = 0.30f, [MaterialParameterNames.Metallic] = 0f }
        };
        HairFiberProfile.Default.ApplyTo(hairMat);

        AssetHandle<AibouMaterial> physicalSkinHandle = content.RegisterMaterial(physicalSkin);
        AssetHandle<AibouMaterial> stylizedSkinHandle = content.RegisterMaterial(stylizedSkin);
        AssetHandle<AibouMaterial> hairMatHandle = content.RegisterMaterial(hairMat);

        uint headId = renderer.Scene.AddInstance(headMesh, physicalSkinHandle, Matrix4x4.Identity);
        _ = renderer.Scene.AddInstance(groomMesh, hairMatHandle, Matrix4x4.Identity);

        Vector3 frontKey = Vector3.Normalize(new Vector3(-0.5f, -0.35f, -1f));
        Vector3 backKey = Vector3.Normalize(new Vector3(0.15f, -0.2f, 1f));

        try
        {
            // 1. Physical close-up
            renderer.Scene.SunLight = new DirectionalLight
            {
                Direction = frontKey,
                Color = Vector3.One,
                Intensity = 80f,
                PhotometryMode = LightPhotometryMode.Physical,
                CastsShadows = false
            };
            renderer.Scene.Sky.SkyIntensity = 0f;
            renderer.Scene.Sky.IblIntensity = 0f;
            host.RunFrames(3);
            Half[] physicalCapture = PrismGpuFixture.Capture(renderer, host).ToArray();
            double physicalMean = MeanFiniteLuminance(physicalCapture);
            Assert.True(physicalMean > 0.01d, $"{backend} physical close-up must produce non-black HDR luminance.");

            // 2. Backlight shot
            renderer.Scene.SunLight.Direction = backKey;
            host.RunFrames(3);
            Half[] backlightCapture = PrismGpuFixture.Capture(renderer, host).ToArray();
            double backlightMean = MeanFiniteLuminance(backlightCapture);
            Assert.True(backlightMean > 0.0005d, $"{backend} backlit character must exhibit transmission/rim response.");

            // 3. Outdoor shot (sun + sky IBL)
            renderer.Scene.SunLight.Direction = frontKey;
            renderer.Scene.Sky.SkyIntensity = 1.0f;
            renderer.Scene.Sky.IblIntensity = 1.0f;
            host.RunFrames(3);
            Half[] outdoorCapture = PrismGpuFixture.Capture(renderer, host).ToArray();
            double outdoorMean = MeanFiniteLuminance(outdoorCapture);
            Assert.True(outdoorMean > physicalMean, $"{backend} outdoor shot with sky IBL must increase ambient luminance.");

            // 4. Stylized VRM/MToon shot on exact same geometry
            renderer.Scene.SetMaterial(headId, stylizedSkinHandle);
            renderer.Scene.Sky.SkyIntensity = 0f;
            renderer.Scene.Sky.IblIntensity = 0f;
            host.RunFrames(3);
            Half[] stylizedCapture = PrismGpuFixture.Capture(renderer, host).ToArray();
            double stylizedMean = MeanFiniteLuminance(stylizedCapture);
            Assert.True(stylizedMean > 0.01d, $"{backend} stylized MToon portrait must render cleanly.");

            output.WriteLine(
                $"{backend} portrait luminance: physical={physicalMean:F4}, backlight={backlightMean:F4}, " +
                $"outdoor={outdoorMean:F4}, stylized={stylizedMean:F4}.");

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

    private static AibouGroom CreatePortraitGroom()
    {
        var strands = new GroomStrand[8];
        for (int i = 0; i < strands.Length; i++)
        {
            float angle = -1.0f + (2.0f * i / (strands.Length - 1));
            Vector3 root = new(MathF.Sin(angle) * 0.42f, 0.36f, MathF.Cos(angle) * 0.40f);
            strands[i] = new GroomStrand
            {
                ClumpId = i / 2,
                BoneIndex = 0,
                RootWidth = 0.018f,
                TipWidth = 0.005f,
                SelfShadowOpacity = 0.85f,
                ControlPoints =
                [
                    root,
                    root + new Vector3(0f, -0.18f, 0.04f),
                    root + new Vector3(0f, -0.36f, 0.02f)
                ]
            };
        }

        return new AibouGroom
        {
            Name = "GpuPortraitGroom",
            Representation = GroomRepresentation.Strands,
            HeadBoneIndex = 0,
            SelfShadowDensity = 0.75f,
            Strands = strands,
            Lods = AibouGroom.CreateDefaultLods(GroomRepresentation.Strands)
        };
    }

    private static double MeanFiniteLuminance(ReadOnlySpan<Half> rgba16f)
    {
        double sum = 0d;
        int pixels = rgba16f.Length / 4;
        for (int i = 0; i < rgba16f.Length; i += 4)
        {
            float r = (float)rgba16f[i];
            float g = (float)rgba16f[i + 1];
            float b = (float)rgba16f[i + 2];
            Assert.True(float.IsFinite(r) && float.IsFinite(g) && float.IsFinite(b), "Captured HDR pixel must be finite.");
            sum += (0.2126d * r) + (0.7152d * g) + (0.0722d * b);
        }
        return pixels > 0 ? sum / pixels : 0d;
    }
}
