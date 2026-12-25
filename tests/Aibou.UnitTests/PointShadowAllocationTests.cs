using System.Numerics;
using Aibou.Rendering;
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
    public void RendererOptions_PointShadowDefaultPreservesLegacyCookedOptionMetadata()
    {
        var options = new RendererOptions();

        Assert.Equal(0, options.MaxShadowedPointLights);
        Assert.False(RendererShaderConfiguration.GetCookRelevantOptions(options).ContainsKey("maxShadowedPointLights"));
        Assert.Contains(
            "maxShadowedPointLights",
            RendererShaderConfiguration.GetCookRelevantOptions(
                new RendererOptions { MaxShadowedPointLights = 1 }).Keys);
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
