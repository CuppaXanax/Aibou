using System.Numerics;
using Aibou.Rendering;
using Aibou.Rendering.Lighting;
using Xunit;

namespace Aibou.UnitTests;

public sealed class AreaLightTests
{
    [Fact]
    public void RectangleSamplesUseCenteredRegularGridAndLtcPatchControls()
    {
        AreaLight light = AreaLight.CreateRectangle(
            Vector3.Zero,
            Quaternion.Identity,
            widthMeters: 4f,
            heightMeters: 2f,
            range: 30f,
            radianceNits: 100f,
            color: Vector3.One,
            sampleCount: 4);
        light.LightLinkMask = 0x1234;

        AreaLightSample first = light.SampleSurface(0);
        AreaLightSample last = light.SampleSurface(3);
        Assert.Equal(new Vector3(-1f, -0.5f, 0f), first.Position);
        Assert.Equal(first.Position, light.SampleSurface(0).Position);
        Assert.Equal(new Vector3(1f, 0.5f, 0f), last.Position);
        Assert.Equal(Vector3.UnitZ, first.Normal);
        Assert.Equal(Vector3.UnitX, first.Tangent);
        Assert.Equal(2f, first.PatchWidthMeters);
        Assert.Equal(1f, first.PatchHeightMeters);
        Assert.Equal(2f, first.SampleArea);
        Assert.Equal(1f / 8f, first.PdfArea);

        var scene = new RenderScene { AreaLightCount = 1 };
        scene.AreaLights[0] = light;
        var builder = new LightingFrameBuilder();
        var block = default(LightingConstantBlock);
        builder.Build(scene, new RendererOptions(), ref block);

        Assert.Equal(4, builder.LocalLightCount);
        for (int i = 0; i < 4; i++)
        {
            LocalLightGpuData packed = builder.LocalLightStaging[i];
            Assert.Equal(6f, packed.DirectionAndType.W);
            Assert.Equal(200f, packed.ColorAndIntensity.W);
            Assert.Equal(new Vector4(Vector3.UnitX, light.MinimumDistanceMeters), packed.SpotAngles);
            Assert.Equal(new Vector4(0x1234, 2f, 1f, 1f), packed.Controls);
        }
    }

    [Fact]
    public void DiskAndTubeHaveCorrectAreaNormalsAndSolidAnglePdfs()
    {
        AreaLight disk = AreaLight.CreateDisk(
            Vector3.Zero, Quaternion.Identity, 2f, 20f, 40f, Vector3.One, sampleCount: 8);
        AreaLightSample diskSample = disk.SampleSurface(2);
        Assert.Equal(MathF.PI * 4f, disk.AreaMetersSquared, 5);
        Assert.Equal(disk.AreaMetersSquared / 8f, diskSample.SampleArea, 5);
        Assert.Equal(Vector3.UnitZ, diskSample.Normal);
        Assert.Equal(Vector3.Zero, diskSample.Tangent);
        Assert.Equal(0f, diskSample.PatchWidthMeters);
        Assert.Equal(0f, diskSample.PatchHeightMeters);
        Assert.Equal(0f, disk.PdfSolidAngle(diskSample.Position - 2f * Vector3.UnitZ, diskSample));
        Assert.True(disk.PdfSolidAngle(diskSample.Position + 2f * Vector3.UnitZ, diskSample) > 0f);

        AreaLight tube = AreaLight.CreateTube(
            Vector3.Zero, Quaternion.Identity, 0.5f, 4f, 20f, 40f, Vector3.One, sampleCount: 6);
        tube.TwoSided = true;
        AreaLightSample tubeSample = tube.SampleSurface(0);
        Assert.Equal(4f * MathF.PI, tube.AreaMetersSquared, 5);
        Assert.Equal(tube.AreaMetersSquared / 6f, tubeSample.SampleArea, 5);
        Assert.Equal(Vector3.UnitX, tubeSample.Normal);
        Assert.InRange(tubeSample.Position.Y, -2f, 2f);
        Assert.Equal(0f, tubeSample.Tangent.Length());
        Assert.True(tube.PdfSolidAngle(tubeSample.Position + 2f * tubeSample.Normal, tubeSample) > 0f);
        Assert.True(tube.PdfSolidAngle(tubeSample.Position - 2f * tubeSample.Normal, tubeSample) > 0f);

        var scene = new RenderScene { AreaLightCount = 2 };
        scene.AreaLights[0] = disk;
        scene.AreaLights[1] = tube;
        var builder = new LightingFrameBuilder();
        var block = default(LightingConstantBlock);
        builder.Build(scene, new RendererOptions(), ref block);
        Assert.Equal(14, builder.LocalLightCount);
        Assert.Equal(0f, builder.LocalLightStaging[0].Controls.Y);
        Assert.Equal(0f, builder.LocalLightStaging[0].Controls.Z);
        Assert.Equal(0f, builder.LocalLightStaging[0].Controls.W);
        Assert.Equal(0f, builder.LocalLightStaging[8].Controls.Y);
        Assert.Equal(0f, builder.LocalLightStaging[8].Controls.Z);
        Assert.Equal(0f, builder.LocalLightStaging[8].Controls.W);
        Assert.Equal(6f, builder.LocalLightStaging[0].DirectionAndType.W);
        Assert.Equal(7f, builder.LocalLightStaging[8].DirectionAndType.W);
        Assert.Equal(new Vector4(-1f, -1f, -1f, disk.MinimumDistanceMeters), builder.LocalLightStaging[0].SpotAngles);
    }

    [Fact]
    public void AreaLightShadowAllocationAssignsPerSampleVisibilitySlots()
    {
        var scene = new RenderScene { AreaLightCount = 1 };
        scene.Camera.Position = new Vector3(0f, 0f, 10f);
        scene.Camera.Target = Vector3.Zero;
        scene.Camera.UpdateMatrices(0, enableJitter: false);
        AreaLight area = AreaLight.CreateRectangle(
            Vector3.Zero, Quaternion.Identity, 2f, 2f, 20f, 10f, Vector3.One, sampleCount: 2);
        area.CastShadows = true;
        area.TwoSided = true;
        scene.AreaLights[0] = area;
        var builder = new LightingFrameBuilder();
        var block = default(LightingConstantBlock);

        builder.Build(scene, new RendererOptions { MaxShadowedAreaLights = 1 }, ref block);

        Assert.Equal(4, builder.ActiveLocalShadowCount);
        Assert.Equal(4f, block.LocalShadowParams.W);
        Assert.Equal(3f, builder.LocalLightStaging[0].Controls.W);
        Assert.Equal(7f, builder.LocalLightStaging[1].Controls.W);
        Assert.NotEqual(default, builder.LocalShadowViewProj[0]);
        Assert.NotEqual(default, builder.LocalShadowViewProj[1]);
        Assert.NotEqual(builder.LocalShadowViewProj[0], builder.LocalShadowViewProj[1]);
    }

    [Fact]
    public void AreaLightCapacityCountsExpandedSamplesAndOriginShiftMovesAllShapes()
    {
        var scene = new RenderScene { AreaLightCount = 3 };
        scene.AreaLights[0] = AreaLight.CreateRectangle(
            Vector3.Zero, Quaternion.Identity, 1f, 1f, 10f, 1f, Vector3.One, sampleCount: 2);
        scene.AreaLights[1] = AreaLight.CreateDisk(
            Vector3.UnitX, Quaternion.Identity, 1f, 10f, 1f, Vector3.One, sampleCount: 3);
        scene.AreaLights[2] = AreaLight.CreateTube(
            Vector3.UnitY, Quaternion.Identity, 1f, 2f, 10f, 1f, Vector3.One, sampleCount: 4);
        scene.ValidateFrameCapacities();
        AreaLightSample[] before =
        [
            scene.AreaLights[0].SampleSurface(0),
            scene.AreaLights[1].SampleSurface(0),
            scene.AreaLights[2].SampleSurface(0)
        ];

        scene.ShiftOrigin(new Vector3(5f, -2f, 3f));
        for (int i = 0; i < scene.AreaLightCount; i++)
        {
            Assert.Equal(before[i].Position + new Vector3(5f, -2f, 3f), scene.AreaLights[i].SampleSurface(0).Position);
        }

        scene.PointLightCount = RenderScene.MaxLocalLights - 8;
        Assert.Throws<InvalidOperationException>(scene.ValidateFrameCapacities);
    }

    [Fact]
    public void AreaLightRejectsInvalidSampleCountAndDimensions()
    {
        AreaLight invalidCount = AreaLight.CreateDisk(
            Vector3.Zero, Quaternion.Identity, 1f, 10f, 1f, Vector3.One, sampleCount: AreaLight.MaxQuadratureSamples + 1);
        Assert.Throws<ArgumentOutOfRangeException>(() => invalidCount.SampleSurface(0));

        AreaLight invalidDimensions = AreaLight.CreateTube(
            Vector3.Zero, Quaternion.Identity, 1f, 0f, 10f, 1f, Vector3.One);
        Assert.Throws<ArgumentOutOfRangeException>(() => invalidDimensions.SampleSurface(0));
    }
}
