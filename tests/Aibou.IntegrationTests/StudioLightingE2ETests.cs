using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.Rendering;
using Aibou.Rendering.Shaders;
using Xunit;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
[Collection("AllocationGate")]
public sealed class StudioLightingE2ETests
{
    private const int Width = 160;
    private const int Height = 90;

    // These bounds are fixed before the first GPU run; do not tune them to observed output.
    private const double AreaRadianceRatioRelativeTolerance = 0.10d;
    private const double MinimumStudioCenterLuminance = 0.1d;
    private const float MinimumStudioHdrRadiance = 1.01f;
    private const double MinimumLinkedReceiverLuminance = 0.05d;
    private const double MaximumUnlinkedReceiverLuminance = 0.005d;
    private const double MaximumDarkProfileLuminance = 0.005d;

    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void AreaStudioRig_ProducesLinearNumericHdrRadiance(string backend)
    {
        using IAibouHost host = CreateAvailableHost(backend);
        host.Start();
        (RendererSubsystem renderer, ContentManager content) = ConfigureGrayCard(host);
        AddStudioRig(renderer, content);

        host.RunFrames(4);
        Half[] lowerRadiance = PrismGpuFixture.Capture(renderer, host).ToArray();
        double lowerY = PrismGpuFixture.MeanCenterLuminance(lowerRadiance, Width, Height);

        ScaleStudioRig(renderer.Scene, 2f);
        Half[] doubledRadiance = PrismGpuFixture.Capture(renderer, host).ToArray();
        double doubledY = PrismGpuFixture.MeanCenterLuminance(doubledRadiance, Width, Height);
        float maximumRadiance = PrismGpuFixture.MaxRgb(doubledRadiance);
        double measuredRatio = doubledY / lowerY;

        Assert.True(lowerY >= MinimumStudioCenterLuminance,
            $"{backend}: the area-light studio rig should illuminate the center; measured Y={lowerY:F4} cd/m².");
        Assert.True(maximumRadiance >= MinimumStudioHdrRadiance,
            $"{backend}: the studio rig should retain scene-linear HDR radiance above one; maximum={maximumRadiance:F3}.");
        Assert.InRange(
            Math.Abs(measuredRatio - 2d) / 2d,
            0d,
            AreaRadianceRatioRelativeTolerance);
    }

    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void DiskAndTube_IlluminateTheCardAndRespectPlanarSidedness(string backend)
    {
        using IAibouHost host = CreateAvailableHost(backend);
        host.Start();
        (RendererSubsystem renderer, ContentManager content) = ConfigureGrayCard(host);
        renderer.Scene.AddInstance(
            content.RegisterMesh(MaterialShaderE2ETests.CreateVerticalQuad(1.4f, 1.4f)),
            PrismGpuFixture.CreateGrayCardMaterial(content),
            Matrix4x4.Identity);
        Vector3 position = new(0f, 0f, 1.2f);
        renderer.Scene.AreaLightCount = 1;
        renderer.Scene.AreaLights[0] = AreaLight.CreateDisk(
            position, Quaternion.Identity, 0.5f, 8f, 120f, Vector3.One, 16);
        host.RunFrames(3);
        double Center() => PrismGpuFixture.MeanCenterLuminance(
            PrismGpuFixture.Capture(renderer, host).Span, Width, Height);
        Assert.True(Center() <= MaximumUnlinkedReceiverLuminance);
        renderer.Scene.AreaLights[0].TwoSided = true;
        Assert.True(Center() >= MinimumStudioCenterLuminance);

        renderer.Scene.AreaLights[0] = AreaLight.CreateTube(
            position, Quaternion.Identity, 0.2f, 1.2f, 8f, 120f, Vector3.One, 32);
        Assert.True(Center() >= MinimumStudioCenterLuminance);
    }

    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void SpotCookieIesAndAreaLightLinks_RenderCorrectlyAndStayAllocationStable(string backend)
    {
        using IAibouHost host = CreateAvailableHost(backend);
        host.Start();
        (RendererSubsystem renderer, ContentManager content) = ConfigureGrayCard(host, distance: 4f);
        AssetHandle<AibouMesh> panel = content.RegisterMesh(
            MaterialShaderE2ETests.CreateVerticalQuad(0.72f, 0.9f));
        AssetHandle<AibouMaterial> material = PrismGpuFixture.CreateGrayCardMaterial(content);
        uint left = renderer.Scene.AddInstance(
            panel, material, Matrix4x4.CreateTranslation(-0.55f, 0f, 0f));
        uint right = renderer.Scene.AddInstance(
            panel, material, Matrix4x4.CreateTranslation(0.55f, 0f, 0f));
        Assert.True(renderer.Scene.SetLightLinkMask(left, 1));
        Assert.True(renderer.Scene.SetLightLinkMask(right, 2));

        LightProfile whiteCookie = new(2, 2, [1f, 1f, 1f, 1f]);
        LightProfile blackCookie = new(2, 2, [0f, 0f, 0f, 0f]);
        LightProfile uniformIes = LightProfile.ParseIes(CreateIes([1f, 1f, 1f]));
        LightProfile blackIes = LightProfile.ParseIes(CreateIes([0f, 0f, 0f]));
        Assert.True(uniformIes.IsIes);
        Assert.Equal(1f, uniformIes.SampleDirection(-Vector3.UnitY));

        SpotLight spot = SpotLight.Create(
            new Vector3(0f, 0f, 1.8f),
            -Vector3.UnitZ,
            range: 5f,
            innerAngleRadians: 0.35f,
            outerAngleRadians: 0.6f,
            color: Vector3.One,
            intensity: 100f);
        spot.PhotometryMode = LightPhotometryMode.Physical;
        spot.SourceRadiusMeters = 0.01f;
        spot.UseRangeAttenuation = false;
        spot.LightLinkMask = 1;
        spot.Cookie = whiteCookie;
        spot.IesProfile = uniformIes;
        renderer.Scene.SpotLights[0] = spot;
        renderer.Scene.SpotLightCount = 1;

        host.RunFrames(4);
        (double linkedSpotY, double unlinkedSpotY) = CaptureReceiverLuminance(renderer, host);
        Assert.True(linkedSpotY >= MinimumLinkedReceiverLuminance,
            $"{backend}: the linked receiver should receive the cookie/IES spot light; Y={linkedSpotY:F4}.");
        Assert.True(unlinkedSpotY <= MaximumUnlinkedReceiverLuminance,
            $"{backend}: a receiver outside the spot link mask should remain dark; Y={unlinkedSpotY:F4}.");

        spot.Cookie = blackCookie;
        renderer.Scene.SpotLights[0] = spot;
        host.RunFrames(2);
        (double blackCookieY, _) = CaptureReceiverLuminance(renderer, host);
        Assert.True(blackCookieY <= MaximumDarkProfileLuminance,
            $"{backend}: a zero-valued cookie should block the spot contribution; Y={blackCookieY:F4}.");

        spot.Cookie = whiteCookie;
        spot.IesProfile = blackIes;
        renderer.Scene.SpotLights[0] = spot;
        host.RunFrames(2);
        (double blackIesY, _) = CaptureReceiverLuminance(renderer, host);
        Assert.True(blackIesY <= MaximumDarkProfileLuminance,
            $"{backend}: a zero-valued IES profile should block the spot contribution; Y={blackIesY:F4}.");

        renderer.Scene.SpotLightCount = 0;
        PointLight point = PointLight.Create(
            new Vector3(0f, 0f, 1.8f), 5f, Vector3.One, intensity: 100f);
        point.PhotometryMode = LightPhotometryMode.Physical;
        point.SourceRadiusMeters = 0.01f;
        point.UseRangeAttenuation = false;
        point.LightLinkMask = 1;
        point.IesProfile = uniformIes;
        renderer.Scene.PointLights[0] = point;
        renderer.Scene.PointLightCount = 1;
        host.RunFrames(3);
        (double linkedPointY, double unlinkedPointY) = CaptureReceiverLuminance(renderer, host);
        Assert.True(linkedPointY >= MinimumLinkedReceiverLuminance,
            $"{backend}: the linked receiver should receive the IES point light; Y={linkedPointY:F4}.");
        Assert.True(unlinkedPointY <= MaximumUnlinkedReceiverLuminance,
            $"{backend}: the point-light mask should exclude the unlinked receiver; Y={unlinkedPointY:F4}.");

        point.IesProfile = blackIes;
        renderer.Scene.PointLights[0] = point;
        host.RunFrames(2);
        (double blackPointIesY, _) = CaptureReceiverLuminance(renderer, host);
        Assert.True(blackPointIesY <= MaximumDarkProfileLuminance,
            $"{backend}: a zero-valued point-light IES profile should block its contribution; Y={blackPointIesY:F4}.");

        renderer.Scene.PointLightCount = 0;
        renderer.Scene.AreaLights[0] = AreaLight.CreateRectangle(
            new Vector3(0f, 0f, 1.2f),
            Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI),
            widthMeters: 1.2f,
            heightMeters: 1.2f,
            range: 5f,
            radianceNits: 120f,
            color: Vector3.One,
            sampleCount: 16);
        AreaLight area = renderer.Scene.AreaLights[0];
        area.LightLinkMask = 1;
        renderer.Scene.AreaLights[0] = area;
        renderer.Scene.AreaLightCount = 1;
        host.RunFrames(3);
        (double linkedAreaY, double unlinkedAreaY) = CaptureReceiverLuminance(renderer, host);
        Assert.True(linkedAreaY >= MinimumLinkedReceiverLuminance,
            $"{backend}: the linked receiver should receive the area light; Y={linkedAreaY:F4}.");
        Assert.True(unlinkedAreaY <= MaximumUnlinkedReceiverLuminance,
            $"{backend}: the area-light mask should exclude the unlinked receiver; Y={unlinkedAreaY:F4}.");

        Assert.True(renderer.Scene.SetLightLinkMask(right, 0));
        host.RunFrames(2);
        (_, double wildcardInstanceY) = CaptureReceiverLuminance(renderer, host);
        Assert.True(wildcardInstanceY >= MinimumLinkedReceiverLuminance,
            $"{backend}: a zero instance mask should receive every local light; Y={wildcardInstanceY:F4}.");

        Assert.True(renderer.Scene.SetLightLinkMask(right, 2));
        area.LightLinkMask = 0;
        renderer.Scene.AreaLights[0] = area;
        host.RunFrames(2);
        (_, double wildcardLightY) = CaptureReceiverLuminance(renderer, host);
        Assert.True(wildcardLightY >= MinimumLinkedReceiverLuminance,
            $"{backend}: a zero light mask should illuminate every receiver group; Y={wildcardLightY:F4}.");

        spot.Cookie = whiteCookie;
        spot.IesProfile = uniformIes;
        spot.LightLinkMask = 1;
        renderer.Scene.SpotLights[0] = spot;
        renderer.Scene.SpotLightCount = 1;
        point.IesProfile = uniformIes;
        renderer.Scene.PointLights[0] = point;
        renderer.Scene.PointLightCount = 1;
        area.LightLinkMask = 1;
        renderer.Scene.AreaLights[0] = area;
        Assert.True(renderer.Scene.SetLightLinkMask(right, 2));
        host.RunFrames(120);

        Action unchangedFrame = () => host.RunFrames(1);
        long unchangedFrameBytes = PrismGpuFixture.MeasureAllocations(
            unchangedFrame, warmupFrames: 0, measuredFrames: 30);
        int editIndex = 0;
        Action editedFrame = () =>
        {
            float scale = (editIndex++ & 1) == 0 ? 0.9f : 1.1f;
            AreaLight changingArea = renderer.Scene.AreaLights[0];
            changingArea.RadianceNits = 120f * scale;
            renderer.Scene.AreaLights[0] = changingArea;
            SpotLight changingSpot = renderer.Scene.SpotLights[0];
            changingSpot.Intensity = 100f * scale;
            renderer.Scene.SpotLights[0] = changingSpot;
            PointLight changingPoint = renderer.Scene.PointLights[0];
            changingPoint.Intensity = 100f * scale;
            renderer.Scene.PointLights[0] = changingPoint;
            host.RunFrames(1);
        };
        for (int i = 0; i < 120; i++)
        {
            editedFrame();
        }

        ShaderLibrary shaders = renderer.ShaderLibrary!;
        int compiledVariants = shaders.VariantCache.CompiledCount;
        int createdPipelines = shaders.Pipelines.CreatedCount;
        int pipelineMisses = shaders.Pipelines.MissCount;
        long editedFrameBytes = PrismGpuFixture.MeasureAllocations(
            editedFrame, warmupFrames: 0, measuredFrames: 30);
        Assert.Equal(unchangedFrameBytes, editedFrameBytes);
        if (backend == "d3d12")
        {
            Assert.Equal(0L, editedFrameBytes);
        }

        Assert.Equal(compiledVariants, shaders.VariantCache.CompiledCount);
        Assert.Equal(createdPipelines, shaders.Pipelines.CreatedCount);
        Assert.Equal(pipelineMisses, shaders.Pipelines.MissCount);
    }

    private static (RendererSubsystem Renderer, ContentManager Content) ConfigureGrayCard(
        IAibouHost host,
        float distance = 3f)
    {
        RendererSubsystem renderer = host.Services.GetRequiredService<RendererSubsystem>();
        ContentManager content = host.Services.GetRequiredService<ContentManager>();
        PrismGpuFixture.ConfigureCamera(renderer, Width, Height, distance);
        PrismGpuFixture.ConfigurePhysicalImaging(renderer);
        renderer.Scene.SunLight = new DirectionalLight
        {
            Direction = -Vector3.UnitZ,
            Color = Vector3.One,
            Intensity = 0f,
            CastsShadows = false
        };
        return (renderer, content);
    }

    private static void AddStudioRig(RendererSubsystem renderer, ContentManager content)
    {
        renderer.Scene.AddInstance(
            content.RegisterMesh(MaterialShaderE2ETests.CreateVerticalQuad(1.4f, 1.4f)),
            PrismGpuFixture.CreateGrayCardMaterial(content),
            Matrix4x4.Identity);

        Quaternion downward = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI);
        renderer.Scene.AreaLights[0] = AreaLight.CreateRectangle(
            new Vector3(0f, 0f, 1.1f), downward, 1.4f, 1.4f, 5f, 120f,
            Vector3.One, sampleCount: 16);
        renderer.Scene.AreaLights[1] = AreaLight.CreateRectangle(
            new Vector3(-0.65f, 0.25f, 1f), downward, 0.9f, 0.8f, 5f, 45f,
            new Vector3(1f, 0.76f, 0.55f), sampleCount: 16);
        renderer.Scene.AreaLights[2] = AreaLight.CreateRectangle(
            new Vector3(0.65f, 0.25f, 1f), downward, 0.9f, 0.8f, 5f, 35f,
            new Vector3(0.55f, 0.72f, 1f), sampleCount: 16);
        renderer.Scene.AreaLightCount = 3;
    }

    private static void ScaleStudioRig(RenderScene scene, float scale)
    {
        for (int i = 0; i < scene.AreaLightCount; i++)
        {
            AreaLight light = scene.AreaLights[i];
            light.RadianceNits *= scale;
            scene.AreaLights[i] = light;
        }
    }

    private static (double Left, double Right) CaptureReceiverLuminance(
        RendererSubsystem renderer,
        IAibouHost host)
    {
        ReadOnlyMemory<Half> capture = PrismGpuFixture.Capture(renderer, host);
        return (
            SampleWorldLuminance(capture.Span, renderer.Scene.Camera, new Vector3(-0.55f, 0f, 0f)),
            SampleWorldLuminance(capture.Span, renderer.Scene.Camera, new Vector3(0.55f, 0f, 0f)));
    }

    private static double SampleWorldLuminance(
        ReadOnlySpan<Half> rgba,
        in CameraState camera,
        Vector3 worldPosition)
    {
        (int x, int y) = MaterialShaderE2ETests.ProjectWorldToPixel(
            camera, worldPosition, Width, Height);
        return PrismGpuFixture.MeanLuminanceInRegion(
            rgba, Width, Height, (float)x / (Width - 1), (float)y / (Height - 1));
    }

    private static string CreateIes(float[] candela) =>
        "IESNA:LM-63-2002\n[Studio profile]\nTILT=NONE\n" +
        "1 1000 1 3 1 1 2 0 0 0 1 1 100\n" +
        "0 90 180\n0\n" +
        $"{candela[0]} {candela[1]} {candela[2]}\n";

    private static IAibouHost CreateAvailableHost(string backend)
    {
        (bool available, string detail) = PrismGpuFixture.ProbeBackend(backend);
        if (!available)
        {
            throw Xunit.Sdk.SkipException.ForSkip($"{backend} unavailable: {detail}");
        }

        return PrismGpuFixture.CreateHost(backend, Width, Height);
    }
}
