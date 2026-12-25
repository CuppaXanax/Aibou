using System.Numerics;
using Aibou.Rendering;
using Aibou.Rendering.Dispatch;
using Aibou.Rendering.Lighting;
using Xunit;

namespace Aibou.UnitTests;

public sealed class PointShadowAllocationTests
{
    [Fact]
    public void LightingFrameBuilder_AssignsSixContiguousAtlasSlotsPerPointLight()
    {
        var scene = CreateScene();
        scene.PointLights[scene.PointLightCount++] = new PointLight
        {
            Position = Vector3.Zero,
            Intensity = 10f,
            Range = 20f,
            CastShadows = true,
            ShadowBias = 0.003f
        };
        var builder = new LightingFrameBuilder();
        var options = new RendererOptions { MaxShadowedSpotLights = 0, MaxShadowedPointLights = 1 };
        LightingConstantBlock block = default;

        builder.Build(scene, options, ref block);

        Assert.Equal(6, builder.ActiveLocalShadowCount);
        Assert.Equal(6f, block.LocalShadowParams.W);
        Assert.Equal(0f, builder.LocalLightStaging[0].SpotAngles.Z);
        for (int face = 0; face < ClusterMath.PointShadowFaceCount; face++)
        {
            Assert.Equal(
                new Vector4((face & 3) * 0.25f, (face >> 2) * 0.25f, 0.25f, 0.25f),
                builder.LocalShadowStaging[face].AtlasRect);
            Assert.Equal(0.003f, builder.LocalShadowStaging[face].DepthParams.W, 5);
            Assert.NotEqual(default, builder.LocalShadowViewProj[face]);
        }

        Assert.True(builder.LocalShadowViewProj[0] != builder.LocalShadowViewProj[1]);
        Assert.True(builder.LocalShadowViewProj[2] != builder.LocalShadowViewProj[3]);
        Assert.True(builder.LocalShadowViewProj[4] != builder.LocalShadowViewProj[5]);
    }

    [Fact]
    public void LightingFrameBuilder_SkipsPointCubeWhenFewerThanSixSharedSlotsRemain()
    {
        var scene = CreateScene();
        for (int i = 0; i < 11; i++)
        {
            scene.SpotLights[scene.SpotLightCount++] = CreateSpot(100f - i);
        }

        scene.PointLights[scene.PointLightCount++] = new PointLight
        {
            Position = Vector3.Zero,
            Intensity = 80f,
            Range = 20f,
            CastShadows = true
        };
        for (int i = 0; i < 6; i++)
        {
            scene.SpotLights[scene.SpotLightCount++] = CreateSpot(70f - i);
        }

        var builder = new LightingFrameBuilder();
        var options = new RendererOptions { MaxShadowedSpotLights = 16, MaxShadowedPointLights = 1 };
        LightingConstantBlock block = default;

        builder.Build(scene, options, ref block);

        Assert.Equal(16, builder.ActiveLocalShadowCount);
        Assert.Equal(-1f, builder.LocalLightStaging[0].SpotAngles.Z);
        Assert.Equal(16f, block.LocalShadowParams.W);
        Assert.Equal(0f, builder.LocalLightStaging[1].SpotAngles.Z);
        Assert.Equal(15f, builder.LocalLightStaging[16].SpotAngles.Z);
    }

    [Fact]
    public void LightingFrameBuilder_AllocatesSpotAndPointShadowsFromOneSharedAtlas()
    {
        var scene = CreateScene();
        scene.SpotLights[scene.SpotLightCount++] = CreateSpot(20f);
        scene.PointLights[scene.PointLightCount++] = new PointLight
        {
            Position = Vector3.Zero,
            Intensity = 10f,
            Range = 20f,
            CastShadows = true
        };
        var builder = new LightingFrameBuilder();
        var options = new RendererOptions { MaxShadowedSpotLights = 1, MaxShadowedPointLights = 1 };
        LightingConstantBlock block = default;

        builder.Build(scene, options, ref block);

        Assert.Equal(7, builder.ActiveLocalShadowCount);
        Assert.Equal(0f, builder.LocalLightStaging[1].SpotAngles.Z);
        Assert.Equal(1f, builder.LocalLightStaging[0].SpotAngles.Z);
        for (int face = 0; face < ClusterMath.PointShadowFaceCount; face++)
        {
            Assert.Equal(
                new Vector4(((face + 1) & 3) * 0.25f, ((face + 1) >> 2) * 0.25f, 0.25f, 0.25f),
                builder.LocalShadowStaging[face + 1].AtlasRect);
        }

        Assert.Equal(7f, block.LocalShadowParams.W);
    }

    [Fact]
    public void LightingFrameBuilder_PointShadowSelectionIsStableAcrossRepeatedJitteredBuilds()
    {
        var scene = CreateScene();
        scene.PointLights[scene.PointLightCount++] = new PointLight
        {
            Position = new Vector3(-0.25f, 0f, 0f),
            Intensity = 10f,
            Range = 20f,
            CastShadows = true
        };
        scene.PointLights[scene.PointLightCount++] = new PointLight
        {
            Position = new Vector3(0.25f, 0f, 0f),
            Intensity = 10f,
            Range = 20f,
            CastShadows = true
        };
        var builder = new LightingFrameBuilder();
        var options = new RendererOptions { MaxShadowedSpotLights = 0, MaxShadowedPointLights = 1 };
        LightingConstantBlock block = default;

        builder.Build(scene, options, ref block);
        float firstSlot = builder.LocalLightStaging[0].SpotAngles.Z;
        Matrix4x4 firstFace = builder.LocalShadowViewProj[0];
        scene.Camera.JitterOffset = new Vector2(0.25f, -0.25f);
        builder.Build(scene, options, ref block);

        Assert.Equal(firstSlot, builder.LocalLightStaging[0].SpotAngles.Z);
        Assert.Equal(-1f, builder.LocalLightStaging[1].SpotAngles.Z);
        Assert.Equal(firstFace, builder.LocalShadowViewProj[0]);
        Assert.Equal(6, builder.ActiveLocalShadowCount);
    }

    [Fact]
    public void LightingFrameBuilder_SupportsMoreThanSixteenSpotShadowSlots()
    {
        var scene = CreateScene();
        for (int i = 0; i < 20; i++)
        {
            scene.SpotLights[scene.SpotLightCount++] = CreateSpot(20f + i);
        }

        var builder = new LightingFrameBuilder();
        var options = new RendererOptions
        {
            MaxShadowedSpotLights = 20,
            LocalShadowSlotBudget = 20
        };
        LightingConstantBlock block = default;

        builder.Build(scene, options, ref block);

        Assert.Equal(20, builder.ActiveLocalShadowCount);
        Assert.Equal(5, builder.LocalShadowGridSize);
        Assert.Equal(20f, block.LocalShadowParams.W);
        Assert.Equal(0f, builder.LocalLightStaging[19].SpotAngles.Z);
        Assert.Equal(19f, builder.LocalLightStaging[0].SpotAngles.Z);
    }

    [Fact]
    public void LightingFrameBuilder_ScalesPointShadowResidencyAndEvictsByPriorityAfterMotion()
    {
        var scene = CreateScene();
        scene.PointLightCount = 4;
        scene.PointLights[0] = new PointLight { Position = new Vector3(-5f, 0f, 0f), Intensity = 60f, Range = 20f, CastShadows = true };
        scene.PointLights[1] = new PointLight { Position = new Vector3(4f, 0f, 0f), Intensity = 10f, Range = 20f, CastShadows = true };
        scene.PointLights[2] = new PointLight { Position = new Vector3(0f, 0f, 4f), Intensity = 10f, Range = 20f, CastShadows = true };
        scene.PointLights[3] = new PointLight { Position = new Vector3(0f, 0f, 100f), Intensity = 1000f, Range = 20f, CastShadows = true };
        var builder = new LightingFrameBuilder();
        var options = new RendererOptions
        {
            MaxShadowedSpotLights = 0,
            MaxShadowedPointLights = 3,
            LocalShadowSlotBudget = 18
        };
        LightingConstantBlock block = default;

        builder.Build(scene, options, ref block);
        Assert.Equal(18, builder.ActiveLocalShadowCount);
        Assert.Equal(5, builder.LocalShadowGridSize);
        Assert.True(builder.LocalLightStaging[0].SpotAngles.Z >= 0f);
        Assert.True(builder.LocalLightStaging[3].SpotAngles.Z < 0f);

        scene.PointLights[3].Position = new Vector3(0f, 0f, 0f);
        builder.Build(scene, options, ref block);

        Assert.Equal(18, builder.ActiveLocalShadowCount);
        Assert.True(builder.LocalLightStaging[3].SpotAngles.Z >= 0f);
        Assert.True(builder.LocalLightStaging[1].SpotAngles.Z < 0f || builder.LocalLightStaging[2].SpotAngles.Z < 0f);
    }

    [Fact]
    public void LightingFrameBuilder_PreservesSharedBeforeViewsShadowSelectionAcrossScreenViews()
    {
        var scene = CreateScene();
        scene.PointLightCount = 2;
        scene.PointLights[0] = new PointLight
        {
            Position = Vector3.Zero,
            Intensity = 20f,
            Range = 15f,
            CastShadows = true
        };
        scene.PointLights[1] = new PointLight
        {
            Position = new Vector3(100f, 0f, 0f),
            Intensity = 20f,
            Range = 15f,
            CastShadows = true
        };
        var builder = new LightingFrameBuilder();
        var options = new RendererOptions { MaxShadowedSpotLights = 0, MaxShadowedPointLights = 1 };
        LightingConstantBlock block = default;

        builder.Build(scene, options, ref block);
        Matrix4x4 firstShadowMatrix = builder.LocalShadowViewProj[0];
        Assert.Equal(0f, builder.LocalLightStaging[0].SpotAngles.Z);
        Assert.Equal(-1f, builder.LocalLightStaging[1].SpotAngles.Z);

        scene.Camera.Position = new Vector3(100f, 0f, 10f);
        scene.Camera.Target = new Vector3(100f, 0f, 0f);
        scene.Camera.UpdateMatrices(1, enableJitter: false);
        builder.Build(scene, options, ref block, preserveLocalShadowSelection: true);

        Assert.Equal(0f, builder.LocalLightStaging[0].SpotAngles.Z);
        Assert.Equal(-1f, builder.LocalLightStaging[1].SpotAngles.Z);
        Assert.Equal(firstShadowMatrix, builder.LocalShadowViewProj[0]);
        Assert.Equal(6, builder.ActiveLocalShadowCount);
        Assert.Equal(6f, block.LocalShadowParams.W);
    }

    [Fact]
    public void LocalShadowViewConstantSlotsRejectPerViewUseAndBudgetMutation()
    {
        Assert.Equal(
            FrameObjectUploader.GetLocalShadowViewConstantSlot(-1, 4, 18) + 1,
            FrameObjectUploader.GetLocalShadowViewConstantSlot(-1, 5, 18));
        Assert.Throws<InvalidOperationException>(() =>
            FrameObjectUploader.GetLocalShadowViewConstantSlot(0, 4, 18));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            FrameObjectUploader.GetLocalShadowViewConstantSlot(-1, 18, 18));
        Assert.Throws<InvalidOperationException>(() =>
            FrameObjectUploader.ValidateLocalShadowSlotBudget(16, 24));
        FrameObjectUploader.ValidateLocalShadowSlotBudget(16, 16);
    }

    [Fact]
    public void RendererOptions_PointShadowDefaultPreservesLegacyCookedOptionMetadata()
    {
        var options = new RendererOptions();

        Assert.Equal(0, options.MaxShadowedPointLights);
        Assert.False(RendererShaderConfiguration.GetCookRelevantOptions(options).ContainsKey("maxShadowedPointLights"));
        Assert.False(RendererShaderConfiguration.GetCookRelevantOptions(options).ContainsKey("maxShadowedAreaLights"));
        Assert.False(RendererShaderConfiguration.GetCookRelevantOptions(options).ContainsKey("localShadowSlotBudget"));
        Assert.Contains(
            "maxShadowedPointLights",
            RendererShaderConfiguration.GetCookRelevantOptions(
                new RendererOptions { MaxShadowedPointLights = 1 }).Keys);
        Assert.Equal(
            "2",
            RendererShaderConfiguration.GetCookRelevantOptions(
                new RendererOptions { MaxShadowedAreaLights = 2 })["maxShadowedAreaLights"]);
        Assert.Equal(
            "24",
            RendererShaderConfiguration.GetCookRelevantOptions(
                new RendererOptions { LocalShadowSlotBudget = 24 })["localShadowSlotBudget"]);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new RendererOptions { MaxShadowedPointLights = ClusterMath.MaxShadowedPointLights + 1 }.Validate());
    }

    private static RenderScene CreateScene()
    {
        var scene = new RenderScene();
        scene.Camera.Position = new Vector3(0f, 0f, 10f);
        scene.Camera.Target = Vector3.Zero;
        scene.Camera.NearPlane = 0.1f;
        scene.Camera.FarPlane = 100f;
        scene.Camera.UpdateMatrices(0, enableJitter: false);
        return scene;
    }

    private static SpotLight CreateSpot(float intensity) => new()
    {
        Position = Vector3.Zero,
        Direction = -Vector3.UnitZ,
        Intensity = intensity,
        Range = 20f,
        InnerCosAngle = 0.9f,
        OuterCosAngle = 0.7f,
        CastShadows = true
    };
}
