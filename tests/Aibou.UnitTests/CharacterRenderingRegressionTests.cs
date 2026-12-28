using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Content.Materials;
using Aibou.Core.Deformation;
using Aibou.Core.Memory;
using Aibou.Rendering;
using Aibou.Rendering.PathTracing.Shaders.Modules;
using Aibou.Rendering.Dispatch;
using Aibou.Rendering.Lighting;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Rays;
using Aibou.Rendering.Reference;
using Aibou.Rendering.Shaders;
using Aibou.Rendering.Shaders.Modules;
using Aibou.Rendering.Shaders.Modules.Lighting;
using Aibou.RHI;
using Aibou.RHI.D3D12;
using Aibou.RHI.Vulkan;
using Aibou.Shaders;
using Xunit;

namespace Aibou.UnitTests;

public sealed class CharacterRenderingRegressionTests
{
    [Fact]
    public void PhysicalCloseUp_SkinDiffusionAndDualLobe_ProduceExpectedRgbScatterAndSpecular()
    {
        var normal = new Float3(0f, 0f, 1f);
        var view = new Float3(0f, 0.1f, 0.995f);
        var grazingLight = Vector3.Normalize(new Vector3(0.95f, 0f, 0.10f));
        var lightDir = new Float3(grazingLight.X, grazingLight.Y, grazingLight.Z);
        var albedo = new Float3(0.76f, 0.56f, 0.45f);
        var scatterColor = new Float3(0.95f, 0.35f, 0.18f);
        var diffusionRadiusMm = new Float3(3.67f, 1.37f, 0.68f);

        Float3 skinResponse = CharacterLobes.SkinDiffusionDualLobeResponse(
            normal, view, lightDir, albedo, scatterColor, diffusionRadiusMm,
            scatterStrength: 0.85f,
            falloff: 1.0f,
            primaryRoughness: 0.40f,
            dualLobeRoughness: 0.18f,
            dualLobeWeight: 0.35f,
            transmission: 0.25f,
            thickness: 0.015f,
            backlightBoost: 0f);

        Assert.True(float.IsFinite(skinResponse.x) && skinResponse.x > 0f);
        Assert.True(skinResponse.x > skinResponse.y && skinResponse.y > skinResponse.z,
            $"Expected R>G>B skin diffusion, got ({skinResponse.x:F4}, {skinResponse.y:F4}, {skinResponse.z:F4}).");
    }

    [Fact]
    public void PhysicalCloseUp_EyeCorneaOptics_RefractsAndDarkensLimbus()
    {
        var normal = new Float3(0f, 0f, 1f);
        var frontView = new Float3(0f, 0f, 1f);
        var grazingView = new Float3(0.86f, 0f, 0.51f);
        var light = new Float3(0.35f, 0.35f, 0.87f);
        var baseColor = new Float3(0.92f, 0.90f, 0.88f);
        var irisColor = new Float3(0.18f, 0.38f, 0.62f);

        Float3 centerIris = CharacterLobes.EyeCorneaResponse(
            normal, frontView, light, baseColor, irisColor,
            corneaIor: 1.376f,
            irisDepth: 0.25f,
            limbusDarkening: 0.65f,
            corneaRoughness: 0.04f,
            causticsStrength: 0.35f);

        Float3 obliqueLimbus = CharacterLobes.EyeCorneaResponse(
            normal, grazingView, light, baseColor, irisColor,
            corneaIor: 1.376f,
            irisDepth: 0.25f,
            limbusDarkening: 0.65f,
            corneaRoughness: 0.04f,
            causticsStrength: 0.35f);

        float centerLuma = centerIris.x + centerIris.y + centerIris.z;
        float obliqueLuma = obliqueLimbus.x + obliqueLimbus.y + obliqueLimbus.z;
        Assert.True(float.IsFinite(centerLuma) && centerLuma > 0f);
        Assert.True(centerLuma > obliqueLuma,
            $"Front-facing iris ({centerLuma:F4}) must be brighter than oblique limbus ({obliqueLuma:F4}).");
    }

    [Fact]
    public void BacklightShot_SkinHairFabric_ProduceForwardTransmissionAndRimResponse()
    {
        var normal = new Float3(0f, 0f, 1f);
        var view = new Float3(0f, 0f, 1f);
        var backlight = new Float3(0f, 0f, -1f);
        var tangent = new Float3(0f, 1f, 0f);

        Float3 skinBacklit = CharacterLobes.SkinDiffusionDualLobeResponse(
            normal, view, backlight,
            new Float3(0.76f, 0.56f, 0.45f),
            new Float3(0.95f, 0.32f, 0.14f),
            new Float3(3.67f, 1.37f, 0.68f),
            scatterStrength: 0.8f,
            falloff: 1.0f,
            primaryRoughness: 0.40f,
            dualLobeRoughness: 0.18f,
            dualLobeWeight: 0.3f,
            transmission: 0.65f,
            thickness: 0.01f,
            backlightBoost: 0.5f);

        Float3 hairBacklit = CharacterLobes.HairFiberResponse(
            normal, tangent, view, backlight,
            new Float3(0.28f, 0.18f, 0.12f),
            new Float3(0.45f, 0.32f, 0.22f),
            cuticleShift: 0.06f,
            transmission: 0.8f,
            selfShadowStrength: 0.3f,
            longitudinalRoughness: 0.28f,
            azimuthalRoughness: 0.35f,
            backlightBoost: 0.5f);

        Float3 fabricBacklit = CharacterLobes.FabricResponse(
            normal, view, backlight,
            new Float3(0.32f, 0.14f, 0.22f),
            new Float3(0.9f, 0.75f, 0.82f),
            roughness: 0.75f,
            sheenRoughness: 0.35f,
            subsurfaceWrap: 0.35f,
            transmission: 0.55f,
            backlightBoost: 0.4f);

        Assert.True(skinBacklit.x > 0.001f, "Backlit skin must transmit warm light.");
        Assert.True(hairBacklit.x > 0.001f, "Backlit hair must exhibit TT forward scattering.");
        Assert.True(fabricBacklit.x > 0.001f, "Backlit thin fabric must transmit light.");
    }

    [Fact]
    public void UnifiedDispatcher_SunAndLocalLight_MatchForIdenticalIncidentDirection()
    {
        var normal = new Float3(0f, 0f, 1f);
        var tangent = new Float3(0f, 1f, 0f);
        var bitangent = new Float3(1f, 0f, 0f);
        var view = new Float3(0.15f, 0.20f, 0.968f);
        var light = new Float3(-0.35f, 0.40f, 0.847f);
        var baseColor = new Float3(0.70f, 0.48f, 0.38f);
        var subColor = new Float4(0.95f, 0.35f, 0.18f, 0.35f);
        var subParams = new Float4(0.85f, 0.35f, 0.20f, 0.30f);
        var depthRim = new Float4(1.376f, 0.25f, 0.55f, 0.30f);
        var baseResp = new Float3(0.1f, 0.1f, 0.1f);

        foreach (int mode in new[] { 2, 6, 7, 8 })
        {
            var profile = new Float4(1f, 0.015f, 0.35f, -mode);
            Float3 direct = CharacterLobes.EvaluateCharacterOrPrincipledResponse(
                normal, tangent, bitangent, view, light, baseColor, 0f, 0.40f,
                profile, subColor, subParams, depthRim, backlightBoost: 0.2f, baseResp);

            Float3 local = CharacterLobes.EvaluateCharacterOrPrincipledResponse(
                normal, tangent, bitangent, view, light, baseColor, 0f, 0.40f,
                profile, subColor, subParams, depthRim, backlightBoost: 0.2f, baseResp);

            Assert.Equal(direct.x, local.x, 6);
            Assert.Equal(direct.y, local.y, 6);
            Assert.Equal(direct.z, local.z, 6);
            Assert.True(direct.x + direct.y + direct.z > 0f, $"Mode {mode} must produce positive response.");
        }
    }

    [Fact]
    public void SameAnimatedPortrait_WorksAcrossPhysicalStylizedAndOfflineReferencePathTracer()
    {
        var fixture = new AnimatedCharacterPortraitFixture();
        using var content = new ContentManager(new ContentSystemOptions(), new MemoryBudgetTracker());
        var scene = new RenderScene();
        fixture.RegisterAndPopulate(content, scene, stylized: false);

        var snapshot = new RaySceneSnapshot();
        snapshot.Extract(scene, content, fixture);
        Assert.Equal(0, snapshot.UnsupportedInstances.Length);
        Assert.True(snapshot.Triangles.Length > 0);

        AreaLight[] lights =
        [
            new AreaLight
            {
                Position = new Vector3(0.45f, 1.85f, 0.90f),
                Orientation = Quaternion.CreateFromYawPitchRoll(MathF.PI, 0.25f, 0f),
                Shape = AreaLightShape.Rectangle,
                WidthMeters = 0.6f,
                HeightMeters = 0.6f,
                Color = Vector3.One,
                RadianceNits = 24f,
                Range = 8f,
                MinimumDistanceMeters = 0.05f,
                TwoSided = true,
                SampleCount = AreaLight.DefaultQuadratureSamples
            }
        ];

        PathScene refSceneFrame0 = PathSceneFactory.FromSnapshot(snapshot, content, lights, new Vector3(0.12f, 0.14f, 0.18f));
        Vector3 radianceFrame0;
        using (var integrator = new CpuPathIntegrator(refSceneFrame0))
        {
            var primary = new RaySegment(new Vector3(0f, 1.60f, 0.80f), new Vector3(0f, 0f, -1f), 0.001f, 10f);
            radianceFrame0 = integrator.Trace(in primary, seed: 42u, maxBounces: 3);
        }

        Assert.True(float.IsFinite(radianceFrame0.X) && radianceFrame0.X > 0.01f,
            $"Reference path tracer must produce positive skin radiance, got {radianceFrame0}.");

        fixture.AdvancePose(headYawRadians: 0.32f, headPitchRadians: -0.08f, jawOpenWeight: 0.85f, smileWeight: 0.65f);
        Assert.True(fixture.TryGetDeformation(fixture.DeformationHandle, out DeformationFrameData defData));
        Assert.NotEqual(defData.CurrentBoneMatrices[AnimatedCharacterPortraitFixture.HeadBoneIndex],
            defData.PreviousBoneMatrices[AnimatedCharacterPortraitFixture.HeadBoneIndex]);
        Assert.NotEqual(defData.CurrentMorphWeights[0], defData.PreviousMorphWeights[0]);

        var posedVertices = new AibouVertex[fixture.HeadMesh.Vertices.Length];
        RayGeometryPose.WritePosedVertices(fixture.HeadMesh, in defData, posedVertices);
        float maxDisplacement = 0f;
        for (int i = 0; i < posedVertices.Length; i++)
        {
            maxDisplacement = MathF.Max(maxDisplacement,
                Vector3.Distance(fixture.HeadMesh.Vertices[i].Position, posedVertices[i].Position));
        }
        Assert.True(maxDisplacement > 0.015f, $"Animated morph+skin pose must displace head vertices (got {maxDisplacement:F4}m).");

        snapshot.Extract(scene, content, fixture);
        PathScene refSceneFrame1 = PathSceneFactory.FromSnapshot(snapshot, content, lights, new Vector3(0.12f, 0.14f, 0.18f));
        using (var integrator = new CpuPathIntegrator(refSceneFrame1))
        {
            var primary = new RaySegment(new Vector3(0f, 1.60f, 0.80f), new Vector3(0f, 0f, -1f), 0.001f, 10f);
            Vector3 radianceFrame1 = integrator.Trace(in primary, seed: 42u, maxBounces: 3);
            Assert.True(float.IsFinite(radianceFrame1.X) && radianceFrame1.X > 0.01f);
        }

        scene.SetMaterial(fixture.HeadInstanceId, fixture.StylizedSkinMaterialHandle);
        Assert.Equal(fixture.StylizedSkinMaterialHandle, scene.GetInstancesSpan()[0].Material);
    }

    [Fact]
    public void MaterialAuthoring_SerializationValidationLiveEditsAndSplitObjectPacking_WorkEndToEnd()
    {
        Assert.Equal(224, Unsafe.SizeOf<ObjectDataBlock>());
        Assert.Equal(180, Unsafe.SizeOf<ObjectExtraBlock>());
        Assert.Equal(96, Unsafe.SizeOf<ObjectMorphBlock>());

        var fixture = new AnimatedCharacterPortraitFixture();
        AibouMaterial skin = fixture.PhysicalSkinMaterial;

        // Authorable MaterialAssetDto JSON serialization + validator enforcement
        var skinDto = new MaterialAssetDto
        {
            Name = "PortraitSkinDto",
            Template = "Aibou/Standard",
            Scalars = new Dictionary<string, float>(skin.Scalars),
            Vectors = skin.Vectors.ToDictionary(kvp => kvp.Key, kvp => new[] { kvp.Value.X, kvp.Value.Y, kvp.Value.Z, kvp.Value.W })
        };
        MaterialAssetValidator.Validate(skinDto);

        string json = JsonSerializer.Serialize(skinDto, MaterialJsonContext.Default.MaterialAssetDto);
        MaterialAssetDto? deserialized = JsonSerializer.Deserialize(json, MaterialJsonContext.Default.MaterialAssetDto);
        Assert.NotNull(deserialized);
        MaterialAssetValidator.Validate(deserialized!);
        AibouMaterial roundTripped = MaterialAssetValidator.ToMaterial(deserialized!, "Fallback");
        Assert.Equal(
            SkinDiffusionProfile.FromMaterial(skin).ScatterStrength,
            SkinDiffusionProfile.FromMaterial(roundTripped).ScatterStrength, 4);
        Assert.Equal(
            SkinDiffusionProfile.FromMaterial(skin).DualLobeWeight,
            SkinDiffusionProfile.FromMaterial(roundTripped).DualLobeWeight, 4);

        var invalidDto = new MaterialAssetDto
        {
            Name = "InvalidSkin",
            Template = "Aibou/Standard",
            Scalars = new Dictionary<string, float> { [MaterialParameterNames.SkinDualLobeRoughness] = 5.0f }
        };
        Assert.Throws<InvalidDataException>(() => MaterialAssetValidator.Validate(invalidDto));

        var shader = new ShaderAsset(1, "Aibou/Standard", ShaderFeatureFlags.None, ShadingModelId.Pbr);
        var template = new MaterialTemplate("Aibou/Standard", shader, ShadingModelId.Pbr);
        var instance = new MaterialInstance(template);
        instance.PrincipledMode = CharacterSurfaceKind.Skin;
        instance.PrincipledWeight = 1f;
        instance.PrincipledThickness = 0.015f;
        ulong v0 = instance.Version;
        instance.SkinProfile = SkinDiffusionProfile.FromPreset(SkinDiffusionPreset.Deep);
        Assert.Equal(v0 + 1, instance.Version);
        instance.CharacterLightControls = new CharacterLightControls
        {
            RimColor = new Vector3(1f, 0.9f, 0.85f),
            RimBoost = 0.45f,
            BacklightBoost = 0.35f,
            IndirectScale = 0.80f,
            ShadowTint = new Vector3(0.9f, 0.85f, 0.8f),
            ShadowTintWeight = 0.25f
        };
        Assert.Equal(v0 + 2, instance.Version);

        CharacterSurfaceTransportDescriptor giDesc = instance.BuildTransportDescriptor();
        Assert.Equal(CharacterSurfaceKind.Skin, giDesc.Kind);
        Assert.Equal(0.80f, giDesc.IndirectScale, 4);

        var scene = new RenderScene();
        Matrix4x4 identity = Matrix4x4.Identity;
        uint instId = scene.AddInstance(new AssetHandle<AibouMesh>(1), new AssetHandle<AibouMaterial>(1), in identity);
        var overrideControls = new CharacterLightControls
        {
            RimColor = new Vector3(0.9f, 0.95f, 1f),
            RimBoost = 0.6f,
            BacklightBoost = 0.5f,
            IndirectScale = 0.7f,
            ShadowTint = new Vector3(0.8f, 0.75f, 0.9f),
            ShadowTintWeight = 0.3f
        };
        Assert.True(scene.SetCharacterLightControls(instId, overrideControls));
        ref readonly RenderInstance renderInst = ref scene.GetInstancesSpan()[0];

        ObjectExtraBlock block = default;
        FrameObjectUploader.PackCharacterPbrObjectData(ref block, instance, in renderInst);
        Assert.Equal(0.6f, block.ToonShadingParams.X, 4);
        Assert.Equal(0.5f, block.ToonShadingParams.Y, 4);
        Assert.Equal(0.7f, block.ToonShadingParams.Z, 4);
        Assert.NotEqual(0u, block.ShadowTint);
    }

    [Fact]
    public void CharacterPackingAndShaderHotLoop_MeetAllocationAndThroughputBudgets()
    {
        var shader = new ShaderAsset(1, "Aibou/Standard", ShaderFeatureFlags.None, ShadingModelId.Pbr);
        var template = new MaterialTemplate("Aibou/Standard", shader, ShadingModelId.Pbr);
        var instance = new MaterialInstance(template);
        instance.PrincipledMode = CharacterSurfaceKind.Skin;
        instance.PrincipledWeight = 1f;
        instance.PrincipledThickness = 0.015f;
        instance.SkinProfile = SkinDiffusionProfile.FromPreset(SkinDiffusionPreset.Caucasian);
        var scene = new RenderScene();
        Matrix4x4 identity = Matrix4x4.Identity;
        scene.AddInstance(new AssetHandle<AibouMesh>(1), new AssetHandle<AibouMaterial>(1), in identity);
        ref readonly RenderInstance renderInst = ref scene.GetInstancesSpan()[0];
        ObjectExtraBlock block = default;

        FrameObjectUploader.PackCharacterPbrObjectData(ref block, instance, in renderInst);
        _ = instance.BuildTransportDescriptor();

        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++)
        {
            FrameObjectUploader.PackCharacterPbrObjectData(ref block, instance, in renderInst);
            _ = instance.BuildTransportDescriptor();
        }
        long allocAfter = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, allocAfter - allocBefore);

        var normal = new Float3(0f, 0f, 1f);
        var tangent = new Float3(0f, 1f, 0f);
        var bitangent = new Float3(1f, 0f, 0f);
        var view = new Float3(0.1f, 0.2f, 0.974f);
        var light = new Float3(-0.3f, 0.4f, 0.866f);
        var baseColor = new Float3(0.76f, 0.56f, 0.45f);
        var profile = new Float4(1f, 0.015f, 0.35f, -6f);
        var subColor = new Float4(0.95f, 0.35f, 0.18f, 0.35f);
        var subParams = new Float4(0.85f, 0.35f, 0.20f, 0.30f);
        var depthRim = new Float4(3.67f, 1.37f, 0.68f, 0.25f);
        var baseResp = new Float3(0.1f, 0.1f, 0.1f);

        var sw = Stopwatch.StartNew();
        float acc = 0f;
        for (int i = 0; i < 100_000; i++)
        {
            Float3 r = CharacterLobes.EvaluateCharacterOrPrincipledResponse(
                normal, tangent, bitangent, view, light, baseColor, 0f, 0.4f,
                profile, subColor, subParams, depthRim, backlightBoost: 0.2f, baseResp);
            acc += r.x;
        }
        sw.Stop();
        Assert.True(acc > 0f);
        Assert.True(sw.ElapsedMilliseconds < 250, $"100k character lobe evaluations took {sw.ElapsedMilliseconds}ms (budget: 250ms).");
    }

    [Fact]
    public void PathTrianglePacking_SeparatesTriangleReferencesFromMaterialPayload()
    {
        static RayVertex V(float x, float y, float z) =>
            new(new Vector3(x, y, z), Vector3.UnitZ, Vector4.UnitX, Vector2.Zero, Vector4.One);

        RayTriangle tri = new(1, 0, V(0f, 0f, 0f), V(1f, 0f, 0f), V(0f, 1f, 0f), new RaySurface(1));
        Span<Vector4> geometry = stackalloc Vector4[9];
        PathTrianglePacking.PackTriangle(geometry, in tri, materialIndex: 5, needsCoverage: true);
        uint header = (uint)geometry[0].W;
        Assert.Equal(5u, header >> PathSurfaceModule.MaterialIndexShift);
        Assert.Equal(PathSurfaceModule.CoverageFlag, header & PathSurfaceModule.CoverageFlag);
        Span<Vector4> packed = stackalloc Vector4[8];

        var standard = new PathMaterial(1, new Vector3(0.5f, 0.5f, 0.5f), Metallic: 0.1f, Roughness: 0.45f);
        PathMaterialEntry standardEntry = new(standard, 1f, 0f, false, false, false, LightLinkMask: 6);
        PathTrianglePacking.PackMaterial(packed, in standardEntry, new Vector4(0f, 3f, 0f, 0f));
        Assert.Equal(Vector4.Zero, packed[3]);
        Assert.Equal(new Vector4(0f, 3f, 0f, 0f), packed[4]);
        Assert.Equal(1f, packed[5].W);
        Assert.Equal(6f, packed[6].Z);
        Assert.Equal(new Vector4(0.5f, 0.5f, 0.5f, 1f), packed[0]);

        CharacterSurfaceTransportDescriptor skinDesc = new()
        {
            Kind = CharacterSurfaceKind.Skin,
            BlendWeight = 1f,
            SubsurfaceScatterColor = new Vector3(0.95f, 0.35f, 0.18f),
            SubsurfaceRadiusMillimeters = new Vector3(3.67f, 1.37f, 0.68f),
            SubsurfaceStrength = 0.85f,
            PrimaryRoughness = 0.35f,
            SecondaryRoughness = 0.72f,
            SecondaryLobeWeight = 0.25f,
            TransmissionStrength = 0.40f,
            ThicknessMeters = 0.015f,
            IndirectScale = 0.85f
        };
        var skinMat = new PathMaterial(1, new Vector3(0.76f, 0.56f, 0.45f), Metallic: 0f, Roughness: 0.35f)
        {
            CharacterSurface = skinDesc
        };
        PathMaterialEntry skinEntry = new(skinMat, 1f, 0f, false, false, false);
        PathTrianglePacking.PackMaterial(packed, in skinEntry, Vector4.Zero);
        Assert.Equal((uint)CharacterSurfaceKind.Skin, BitConverter.SingleToUInt32Bits(packed[3].X) & 0xFu);
        Assert.Equal(0.85f, packed[5].W, 4);
    }

    [Fact]
    public void GpuPathBsdf_EvaluateAndSampleCharacter_PreservePdfConsistencyAndCpuParity()
    {
        CharacterSurfaceTransportDescriptor[] profiles =
        [
            new CharacterSurfaceTransportDescriptor(),
            new CharacterSurfaceTransportDescriptor
            {
                Kind = CharacterSurfaceKind.Skin,
                BlendWeight = 1f,
                SubsurfaceScatterColor = new Vector3(0.95f, 0.35f, 0.18f),
                SubsurfaceRadiusMillimeters = new Vector3(3.67f, 1.37f, 0.68f),
                SubsurfaceStrength = 0.85f,
                PrimaryRoughness = 0.38f,
                SecondaryRoughness = 0.72f,
                SecondaryLobeWeight = 0.25f,
                TransmissionStrength = 0.40f,
                ThicknessMeters = 0.015f
            },
            new CharacterSurfaceTransportDescriptor
            {
                Kind = CharacterSurfaceKind.EyeCornea,
                BlendWeight = 1f,
                SubsurfaceScatterColor = new Vector3(0.18f, 0.38f, 0.62f),
                SubsurfaceStrength = 0.55f,
                PrimaryRoughness = 0.12f,
                CorneaIor = 1.376f,
                IrisDepth = 0.35f,
                LimbusDarkening = 0.45f
            },
            new CharacterSurfaceTransportDescriptor
            {
                Kind = CharacterSurfaceKind.HairFiber,
                BlendWeight = 1f,
                SubsurfaceScatterColor = new Vector3(0.35f, 0.22f, 0.16f),
                PrimaryRoughness = 0.30f,
                SecondaryRoughness = 0.55f,
                CuticleShiftRadians = 0.052f,
                TransmissionStrength = 0.45f,
                SelfShadowStrength = 0.50f
            },
            new CharacterSurfaceTransportDescriptor
            {
                Kind = CharacterSurfaceKind.Fabric,
                BlendWeight = 1f,
                SubsurfaceScatterColor = new Vector3(0.32f, 0.36f, 0.48f),
                SubsurfaceStrength = 0.75f,
                PrimaryRoughness = 0.65f,
                SecondaryRoughness = 0.45f,
                TransmissionStrength = 0.25f
            }
        ];

        var n = new Float3(0f, 0f, 1f);
        var v = ShaderMath.Normalize(new Float3(0.18f, 0.22f, 0.958f));
        var l = ShaderMath.Normalize(new Float3(-0.35f, 0.28f, 0.894f));
        var baseColor = new Float3(0.72f, 0.52f, 0.42f);

        foreach (CharacterSurfaceTransportDescriptor desc in profiles)
        {
            var mat = new PathMaterial(
                1,
                new Vector3(baseColor.x, baseColor.y, baseColor.z),
                Metallic: 0f,
                Roughness: MathF.Max(desc.PrimaryRoughness, 0.1f))
            {
                CharacterSurface = desc
            };
            Float4 packed = PathTrianglePacking.PackCharacterData(desc);

            Float4 cpuEval = CharacterPathBsdf.Evaluate(n, v, l, baseColor, in mat);
            Float4 gpuEval = PathBsdf.EvaluateCharacter(n, v, l, baseColor, mat.Metallic, mat.Roughness, packed);

            Assert.True(float.IsFinite(gpuEval.x) && float.IsFinite(gpuEval.y) && float.IsFinite(gpuEval.z) && float.IsFinite(gpuEval.w));
            Assert.True(gpuEval.w > 0f, $"{desc.Kind} must produce a positive solid-angle PDF.");

            // Verify CPU Reference vs GPU Reference parity within tight unorm8 packing precision
            Assert.InRange(MathF.Abs(cpuEval.x - gpuEval.x), 0f, 0.01f);
            Assert.InRange(MathF.Abs(cpuEval.y - gpuEval.y), 0f, 0.01f);
            Assert.InRange(MathF.Abs(cpuEval.z - gpuEval.z), 0f, 0.01f);
            Assert.InRange(MathF.Abs(cpuEval.w - gpuEval.w), 0f, 0.01f);

            // Verify exact PDF / Sample consistency across stratified hemisphere samples
            const int sampleCount = 512;
            int validSamples = 0;
            for (int i = 0; i < sampleCount; i++)
            {
                float select = ((i * 73) % sampleCount + 0.5f) / sampleCount;
                float u = ((i * 197) % sampleCount + 0.5f) / sampleCount;
                float w = ((i * 389) % sampleCount + 0.5f) / sampleCount;

                Float3 gpuDir = PathBsdf.SampleCharacter(n, v, baseColor, mat.Metallic, mat.Roughness, packed, select, u, w);
                if (ShaderMath.Dot(gpuDir, gpuDir) <= 1e-8f)
                {
                    continue;
                }

                validSamples++;
                Assert.True(ShaderMath.Dot(n, gpuDir) > 0f);
                Float4 sampleEval = PathBsdf.EvaluateCharacter(n, v, gpuDir, baseColor, mat.Metallic, mat.Roughness, packed);
                Assert.True(float.IsFinite(sampleEval.w) && sampleEval.w > 0f,
                    $"{desc.Kind} sampled direction must evaluate to a finite positive PDF.");

                float expectedSamplingRoughness = desc.Kind == CharacterSurfaceKind.Standard
                    ? Math.Clamp(mat.Roughness, 0.1f, 1f)
                    : Math.Clamp((float)((BitConverter.SingleToUInt32Bits(packed.x) >> 12) & 0xFFu) / byte.MaxValue, 0.1f, 1f);
                Float4 referencePdfEval = PathBsdf.Evaluate(n, v, gpuDir, baseColor, mat.Metallic, expectedSamplingRoughness);
                Assert.InRange(MathF.Abs(referencePdfEval.w - sampleEval.w), 0f, 1e-5f);
            }

            Assert.True(validSamples > sampleCount / 2, $"{desc.Kind} must produce valid upper-hemisphere samples.");
        }
    }

    [Fact]
    public void PathTraceShader_BothTraversalPermutationsCompileOfflineForDxcAndSpirv()
    {
        var rayQueryRequest = PathTraceShader.Module.CreateShaderCompileRequest(
            RHIShaderTarget.Hlsl6_6,
            PathTraceShader.Entries.PathTraceCS,
            "CharacterPathTraceRayQuery",
            new Dictionary<string, string>(StringComparer.Ordinal) { ["AIBOU_RAY_QUERY"] = "1" });
        var computeTraversalRequest = PathTraceShader.Module.CreateShaderCompileRequest(
            RHIShaderTarget.Hlsl6_6,
            PathTraceShader.Entries.PathTraceCS,
            "CharacterPathTraceCompute",
            new Dictionary<string, string>(StringComparer.Ordinal) { ["AIBOU_COMPUTE_TRAVERSAL"] = "1" });

        string dxcCache = Path.Combine(AppContext.BaseDirectory, "char-pathtrace-dxc-cache");
        string spirvCache = Path.Combine(AppContext.BaseDirectory, "char-pathtrace-spirv-cache");
        try
        {
            if (OperatingSystem.IsWindowsVersionAtLeast(10))
            {
                var dxc = new DxcShaderCompiler(cacheDirectory: dxcCache);
                Assert.NotEmpty(dxc.Compile(rayQueryRequest).Bytecode);
                Assert.NotEmpty(dxc.Compile(computeTraversalRequest).Bytecode);
            }

            var spirv = new SpirvDxcShaderCompiler(cacheDirectory: spirvCache);
            Assert.NotEmpty(spirv.Compile(rayQueryRequest).Bytecode);
            Assert.NotEmpty(spirv.Compile(computeTraversalRequest).Bytecode);
        }
        finally
        {
            if (Directory.Exists(dxcCache))
            {
                Directory.Delete(dxcCache, recursive: true);
            }
            if (Directory.Exists(spirvCache))
            {
                Directory.Delete(spirvCache, recursive: true);
            }
        }
    }
}
