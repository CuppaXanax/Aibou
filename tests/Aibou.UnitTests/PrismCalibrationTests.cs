using System.Numerics;
using Aibou.Core.Math;
using Aibou.Rendering;
using Aibou.Rendering.Lighting;
using Aibou.Rendering.PostProcess;
using Xunit;

namespace Aibou.UnitTests;

public sealed class PrismCalibrationTests
{
    [Theory]
    [InlineData(1600u, 900u)]
    [InlineData(900u, 1600u)]
    public void LegacyCamera_ProjectsAnalyticCardCornersInPortraitAndLandscape(uint width, uint height)
    {
        CameraState camera = CameraState.CreateDefault(width, height);
        camera.UpdateMatrices(0, enableJitter: false);

        Assert.Equal(MathF.PI / 3.5f, camera.FovYRadians);
        Assert.Equal(0.1f, camera.NearPlane);
        Assert.Equal(100f, camera.FarPlane);
        Assert.Equal(width, camera.ViewportWidth);
        Assert.Equal(height, camera.ViewportHeight);

        Vector3 forward = Vector3.Normalize(camera.Target - camera.Position);
        Vector3 right = Vector3.Normalize(Vector3.Cross(forward, camera.Up));
        Vector3 up = Vector3.Normalize(Vector3.Cross(right, forward));
        Vector3 center = camera.Position + forward * 2.5f;
        Vector3[] corners =
        [
            center - right * 0.6f - up * 0.4f,
            center + right * 0.6f - up * 0.4f,
            center + right * 0.6f + up * 0.4f,
            center - right * 0.6f + up * 0.4f
        ];

        float aspect = (float)width / height;
        float tanHalfVerticalFov = MathF.Tan(camera.FovYRadians * 0.5f);
        foreach (Vector3 corner in corners)
        {
            Vector3 relative = corner - camera.Position;
            float viewX = Vector3.Dot(relative, right);
            float viewY = Vector3.Dot(relative, up);
            float viewDepth = Vector3.Dot(relative, forward);
            float expectedNdcX = viewX / (viewDepth * tanHalfVerticalFov * aspect);
            float expectedNdcY = viewY / (viewDepth * tanHalfVerticalFov);
            Vector2 expectedPixel = new(
                (expectedNdcX + 1f) * width * 0.5f,
                (1f - expectedNdcY) * height * 0.5f);

            Vector4 clip = Vector4.Transform(new Vector4(corner, 1f), camera.UnjitteredViewProjectionMatrix);
            Vector2 actualPixel = new(
                (clip.X / clip.W + 1f) * width * 0.5f,
                (1f - clip.Y / clip.W) * height * 0.5f);

            Assert.InRange(actualPixel.X, 0f, width);
            Assert.InRange(actualPixel.Y, 0f, height);
            Assert.InRange(Vector2.Distance(actualPixel, expectedPixel), 0f, 0.02f);
        }
    }

    [Fact]
    public void LegacyScene_DefaultSunAndLocalLightPackingPreserveAuthoredValues()
    {
        var scene = new RenderScene();
        Vector3 expectedSunDirection = Vector3.Normalize(new Vector3(-0.55f, -0.8f, -0.45f));
        Assert.Equal(expectedSunDirection, scene.SunLight.Direction);
        Assert.Equal(new Vector3(1f, 0.96f, 0.90f), scene.SunLight.Color);
        Assert.Equal(2.4f, scene.SunLight.Intensity);
        Assert.True(scene.SunLight.CastsShadows);
        Assert.Equal(1.15f, scene.Exposure);

        scene.Camera.UpdateMatrices(0, enableJitter: false);
        PointLight point = PointLight.Create(new Vector3(1f, 2f, 3f), 8f,
            new Vector3(0.8f, 0.4f, 0.2f), intensity: 3f);
        SpotLight spot = SpotLight.Create(new Vector3(-1f, 4f, 2f), new Vector3(0f, -2f, 0f),
            12f, 0.25f, 0.5f, new Vector3(0.3f, 0.6f, 0.9f), intensity: 5f);
        scene.PointLights[scene.PointLightCount++] = point;
        scene.SpotLights[scene.SpotLightCount++] = spot;

        var builder = new LightingFrameBuilder();
        var options = new RendererOptions();
        LightingConstantBlock block = default;
        builder.Build(scene, options, ref block);

        Assert.Equal(-expectedSunDirection,
            new Vector3(block.SunToward.X, block.SunToward.Y, block.SunToward.Z));
        Assert.Equal(2, builder.LocalLightCount);
        Assert.Equal(new Vector4(point.Position, point.Range), builder.LocalLightStaging[0].PositionAndRange);
        Assert.Equal(new Vector4(point.Color, point.Intensity), builder.LocalLightStaging[0].ColorAndIntensity);
        Assert.Equal(Vector4.Zero, builder.LocalLightStaging[0].DirectionAndType);
        Assert.Equal(new Vector4(spot.Position, spot.Range), builder.LocalLightStaging[1].PositionAndRange);
        Assert.Equal(new Vector4(spot.Color, spot.Intensity), builder.LocalLightStaging[1].ColorAndIntensity);
        Assert.Equal(new Vector4(0f, -1f, 0f, 1f), builder.LocalLightStaging[1].DirectionAndType);
        Assert.Equal(new Vector4(spot.InnerCosAngle, spot.OuterCosAngle, -1f, spot.ShadowBias),
            builder.LocalLightStaging[1].SpotAngles);
    }

    [Fact]
    public void LegacyExposureVolumeBlendIsLinearAndAppliesToTheRenderScene()
    {
        const float baseExposure = 1.15f;
        const float volumeExposure = 2.15f;
        var baseProfile = new PostProcessProfile("Legacy base") { Exposure = baseExposure };
        var volumeProfile = new PostProcessProfile("Calibration volume") { Exposure = volumeExposure };
        var output = new PostProcessProfile("Blended output");
        PostProcessVolume[] volumes =
        [
            new(new BoundingBox(new Vector3(-1f), new Vector3(1f)), volumeProfile, blendDistance: 2f, priority: 1)
        ];

        PostProcessVolumeBlender.Evaluate(new Vector3(2f, 0f, 0f), volumes, baseProfile, output);

        float expectedWeight = 1f - (1f / 2f);
        float expectedExposure = baseExposure + (volumeExposure - baseExposure) * expectedWeight;
        Assert.Equal(expectedExposure, output.Exposure, 6);

        var scene = new RenderScene();
        scene.ApplyPostProcessProfile(output);
        Assert.Equal(expectedExposure, scene.Exposure, 6);
    }
}
