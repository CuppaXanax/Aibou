using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.GameTest.Rendering;
using Aibou.Rendering;
using Aibou.Rendering.Lighting;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Shaders;
using Aibou.RHI;
using Aibou.RHI.D3D12;
using Aibou.RHI.Vulkan;
using Xunit;
using Xunit.Abstractions;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
public sealed class TemporalReconstructionGpuTests(ITestOutputHelper output)
{
    private const uint Width = 64;
    private const uint Height = 64;
    private const double MinimumChange = 0.0001d;
    private const double MaximumGhostRatio = 0.45d;

    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void TaaReconstructsAnimatedEdgesTransientGeometryHighlightsAndCameraCuts(string backend)
    {
        (bool available, string detail) = PrismGpuFixture.ProbeBackend(backend);
        if (!available)
        {
            throw Xunit.Sdk.SkipException.ForSkip($"{backend} unavailable: {detail}");
        }

        using var temporal = CreateRig(backend, historyWeight: 0.9f);
        using var currentFrame = CreateRig(backend, historyWeight: 0f);
        temporal.Host.Start();
        currentFrame.Host.Start();

        Assert.Contains(temporal.Renderer.RenderGraphPasses, pass => pass.Name == "TaaPass");
        Assert.Contains(temporal.Renderer.RenderGraphPasses, pass => pass.Name == "SsrPass");

        temporal.Host.RunFrames(4);
        currentFrame.Host.RunFrames(4);
        Half[] edgeStartControl = CapturePair(temporal, currentFrame).Control;
        Half[] edgeEndTemporal = [];
        Half[] edgeEndControl = [];
        for (int step = 1; step <= 5; step++)
        {
            float x = -0.8f + step * 0.12f;
            temporal.Scene.UpdateTransform(temporal.EdgeId, Matrix4x4.CreateTranslation(x, 0f, 0f));
            currentFrame.Scene.UpdateTransform(currentFrame.EdgeId, Matrix4x4.CreateTranslation(x, 0f, 0f));
            (edgeEndTemporal, edgeEndControl) = CapturePair(temporal, currentFrame);
        }

        double edgeRatio = AssertGhostingBound(
            backend, "animated edge", edgeStartControl, edgeEndControl, edgeEndTemporal);

        _ = CapturePair(temporal, currentFrame);
        uint temporalParticle = AddParticle(temporal);
        uint controlParticle = AddParticle(currentFrame);
        _ = CapturePair(temporal, currentFrame);
        Half[] presentControl = CapturePair(temporal, currentFrame).Control;
        Assert.True(temporal.Scene.RemoveInstance(temporalParticle));
        Assert.True(currentFrame.Scene.RemoveInstance(controlParticle));
        (Half[] removedTemporal, Half[] absentControl) = CapturePair(temporal, currentFrame);
        double particleRatio = AssertGhostingBound(
            backend, "removed transient geometry", presentControl, absentControl, removedTemporal,
            MinimumChange, maximumGhostRatio: 0.35d);

        Half[] beforeHighlightControl = CapturePair(temporal, currentFrame).Control;
        Vector3 changedLightDirection = Vector3.Normalize(new Vector3(0.65f, 0.15f, -0.75f));
        temporal.Scene.SunLight.Direction = changedLightDirection;
        currentFrame.Scene.SunLight.Direction = changedLightDirection;
        (Half[] highlightTemporal, Half[] highlightControl) = CapturePair(temporal, currentFrame);
        double highlightRatio = AssertGhostingBound(
            backend, "specular highlight change", beforeHighlightControl, highlightControl, highlightTemporal);

        Half[] beforeCutControl = CapturePair(temporal, currentFrame).Control;
        CameraState cutCamera = CreateCamera(new Vector3(3f, 0f, 0f));
        cutCamera.ResetHistory();
        temporal.Scene.Camera = cutCamera;
        currentFrame.Scene.Camera = cutCamera;
        temporal.Scene.ResetMotionHistory();
        currentFrame.Scene.ResetMotionHistory();
        (Half[] cutTemporal, Half[] cutControl) = CapturePair(temporal, currentFrame);
        double cutRatio = AssertGhostingBound(
            backend, "camera cut", beforeCutControl, cutControl, cutTemporal);

        Assert.Equal(cutControl, cutTemporal);

        if (temporal.Device is VulkanRHIDevice temporalVulkan)
        {
            Assert.Equal(0, temporalVulkan.ValidationErrorCount);
        }
        if (currentFrame.Device is VulkanRHIDevice controlVulkan)
        {
            Assert.Equal(0, controlVulkan.ValidationErrorCount);
        }

        output.WriteLine(
            $"{backend}: mean ghost/change ratios — animated edge {edgeRatio:P1}, " +
            $"transient {particleRatio:P1}, highlight {highlightRatio:P1}, camera cut {cutRatio:P1}.");
    }

    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void UpscaleReusesHistoryDuringMotionAndReseedsOnScaleAndCameraChanges(string backend)
    {
        (bool available, string detail) = PrismGpuFixture.ProbeBackend(backend);
        if (!available)
        {
            throw Xunit.Sdk.SkipException.ForSkip($"{backend} unavailable: {detail}");
        }

        using var temporal = CreateRig(backend, historyWeight: 0.9f, ssr: false);
        using var control = CreateRig(backend, historyWeight: 0f, ssr: false);
        temporal.Host.RunFrames(4);
        control.Host.RunFrames(4);

        void ChangeScale(int samples, double milliseconds, uint expectedWidth)
        {
            for (int i = 0; i < samples; i++)
            {
                temporal.Renderer.UpdateDynamicResolution(milliseconds);
                control.Renderer.UpdateDynamicResolution(milliseconds);
            }
            Assert.Equal(expectedWidth, temporal.Renderer.Options.RenderWidth);
            Assert.Equal(expectedWidth, control.Renderer.Options.RenderWidth);
            var first = CapturePair(temporal, control);
            Assert.Equal(first.Control, first.Temporal);
        }

        ChangeScale(60, 30, Width / 2);
        var initial = CapturePair(temporal, control);
        double reuse = 0;
        double trail = 0;
        int vacated = 0;
        Half[] previous = initial.Control;
        Half[] moving = [];
        Half[] reference = [];
        for (int step = 1; step <= 6; step++)
        {
            Matrix4x4 transform = Matrix4x4.CreateTranslation(-0.8f + 0.18f * step, 0f, 0.3f);
            temporal.Scene.UpdateTransform(temporal.EdgeId, transform);
            control.Scene.UpdateTransform(control.EdgeId, transform);
            (moving, reference) = CapturePair(temporal, control);
            reuse += PrismGpuFixture.MeanAbsoluteRgbDifference(moving, reference);
            for (int i = 0; i < moving.Length; i += 4)
            {
                if ((float)previous[i] > 0.5f && (float)reference[i] < 0.01f)
                {
                    trail += Math.Abs((float)moving[i] - (float)reference[i]);
                    vacated++;
                }
            }
            previous = reference;
        }
        Assert.True(vacated > 0 && trail / vacated < 0.02,
            $"{backend}: red trail {trail:G5} across {vacated} newly exposed samples.");
        Assert.True(reuse > 1e-6, $"{backend}: history had no measurable effect across six upscaled frames.");
        double ratio = AssertGhostingBound(backend, "2x moving foreground", initial.Control, reference, moving);
        output.WriteLine($"{backend}: 2x motion ghost ratio {ratio:P2}; accumulated temporal difference {reuse:G5}.");
        if (Environment.GetEnvironmentVariable("AIBOU_CREATIVE_CAPTURES") is { Length: > 0 } directory)
        {
            Directory.CreateDirectory(directory);
            var display = new PhysicalImagingSettings { ExposureSource = PhysicalExposureSource.Legacy };
            byte[] pixels = display.TransformForPng(moving, (int)Width, (int)Height);
            new GameTestFrameCapture(Width, Height, pixels).SavePng(Path.Combine(directory,
                $"temporal-{backend}-upscale-2x-motion.png"));
        }

        // No scene reset: the camera's own history signal must invalidate this view.
        temporal.Scene.Camera.ResetHistory();
        control.Scene.Camera.ResetHistory();
        var reset = CapturePair(temporal, control);
        Assert.Equal(reset.Control, reset.Temporal);
        _ = CapturePair(temporal, control);
        ChangeScale(300, 8, Width);
        if (temporal.Device is VulkanRHIDevice temporalVulkan)
        {
            Assert.Equal(0, temporalVulkan.ValidationErrorCount);
        }
        if (control.Device is VulkanRHIDevice controlVulkan)
        {
            Assert.Equal(0, controlVulkan.ValidationErrorCount);
        }
    }

    private static Rig CreateRig(string backend, float historyWeight, bool ssr = true)
    {
        AibouHostBuilder builder = AibouHostBuilder.Create();
        if (backend == "d3d12")
        {
            builder.UseD3D12RHI(options =>
            {
                options.InitialWidth = Width;
                options.InitialHeight = Height;
                options.AdapterPreference = RHIAdapterPreference.Default;
            });
        }
        else
        {
            builder.UseVulkanRHI(options =>
            {
                options.InitialWidth = Width;
                options.InitialHeight = Height;
                options.EnableValidation = true;
            });
        }

        IAibouHost host = builder
            .AddContentSystem()
            .AddStandard3DRenderer(options =>
            {
                options.Width = Width;
                options.Height = Height;
                options.EnableTemporalJitter = false;
                options.EnableTaa = true;
                options.TaaHistoryWeight = historyWeight;
                options.TaaSharpening = 0f;
                options.EnableSsr = ssr;
                options.EnableSky = false;
                options.EnableSsao = false;
                options.EnableProbeGi = false;
                options.EnableBloom = false;
                options.EnableFxaa = false;
                options.EnableScreenSpaceOutlines = false;
                options.EnableClusteredLighting = false;
                options.ClearColor = new Color4(0f, 0f, 0f, 1f);
            })
            .Build();

        RendererSubsystem renderer = host.Services.GetRequiredService<RendererSubsystem>();
        ContentManager content = host.Services.GetRequiredService<ContentManager>();
        renderer.Scene.Camera = CreateCamera(new Vector3(0f, 0f, 3f));
        renderer.Scene.Exposure = 1f;
        renderer.Scene.VignetteStrength = 0f;
        renderer.Scene.Sky.SkyIntensity = 0f;
        renderer.Scene.Sky.IblIntensity = 0f;
        renderer.Scene.SunLight = new DirectionalLight
        {
            Direction = -Vector3.UnitZ,
            Color = Vector3.One,
            Intensity = 1f,
            CastsShadows = false
        };

        AssetHandle<AibouMesh> edgeMesh =
            content.RegisterMesh(MaterialShaderE2ETests.CreateVerticalQuad(0.7f, 1.7f));
        AssetHandle<AibouMaterial> edgeMaterial = content.RegisterMaterial(new AibouMaterial
        {
            Name = $"TemporalEdge-{backend}-{historyWeight}",
            ShaderTemplate = ShaderLibrary.UnlitTemplateName,
            Vectors = new(StringComparer.OrdinalIgnoreCase)
            {
                [MaterialParameterNames.BaseColor] = new Vector4(0.9f, 0.15f, 0.04f, 1f)
            }
        });
        uint edgeId = renderer.Scene.AddInstance(
            edgeMesh, edgeMaterial, Matrix4x4.CreateTranslation(-0.8f, 0f, 0f));

        AssetHandle<AibouMesh> sphereMesh =
            content.RegisterMesh(PrismGpuFixture.CreateSphere(0.55f, rings: 16, slices: 24));
        AssetHandle<AibouMaterial> polishedMaterial = content.RegisterMaterial(new AibouMaterial
        {
            Name = $"TemporalHighlight-{backend}-{historyWeight}",
            ShadingModel = MaterialShadingModel.PbrMetallicRoughness,
            Scalars = new(StringComparer.OrdinalIgnoreCase)
            {
                [MaterialParameterNames.Metallic] = 0.35f,
                [MaterialParameterNames.Roughness] = 0.12f
            },
            Vectors = new(StringComparer.OrdinalIgnoreCase)
            {
                [MaterialParameterNames.BaseColor] = new Vector4(0.75f, 0.82f, 0.95f, 1f)
            }
        });
        renderer.Scene.AddInstance(
            sphereMesh, polishedMaterial, Matrix4x4.CreateTranslation(0.85f, 0.45f, 0f));

        return new Rig(host, renderer, host.Services.GetRequiredService<IRHIDevice>(), edgeId);
    }

    private static uint AddParticle(Rig rig)
    {
        ContentManager content = rig.Host.Services.GetRequiredService<ContentManager>();
        AssetHandle<AibouMesh> mesh =
            content.RegisterMesh(MaterialShaderE2ETests.CreateVerticalQuad(0.26f, 0.26f));
        AssetHandle<AibouMaterial> material = content.RegisterMaterial(new AibouMaterial
        {
            Name = "TemporalParticle",
            ShaderTemplate = ShaderLibrary.UnlitTemplateName,
            Vectors = new(StringComparer.OrdinalIgnoreCase)
            {
                [MaterialParameterNames.BaseColor] = new Vector4(0.05f, 1f, 0.15f, 1f),
                [MaterialParameterNames.Emissive] = new Vector4(1.5f, 3f, 0.4f, 0f)
            }
        });
        return rig.Scene.AddInstance(mesh, material, Matrix4x4.CreateTranslation(0.55f, -0.75f, 0f));
    }

    private static CameraState CreateCamera(Vector3 position)
    {
        CameraState camera = CameraState.CreateDefault(Width, Height);
        camera.Position = position;
        camera.Target = Vector3.Zero;
        camera.Up = Vector3.UnitY;
        camera.FovYRadians = MathF.PI / 3f;
        camera.NearPlane = 0.05f;
        camera.FarPlane = 20f;
        camera.ViewportWidth = Width;
        camera.ViewportHeight = Height;
        return camera;
    }

    private static (Half[] Temporal, Half[] Control) CapturePair(Rig temporal, Rig control) =>
        (Capture(temporal), Capture(control));

    private static Half[] Capture(Rig rig)
    {
        Half[] pixels = PrismGpuFixture.Capture(rig.Renderer, rig.Host).ToArray();
        Assert.Equal((int)Width, rig.Renderer.CapturedHdrWidth);
        Assert.Equal((int)Height, rig.Renderer.CapturedHdrHeight);
        Assert.Equal(Width * Height * 4, (uint)pixels.Length);
        for (int i = 0; i < pixels.Length; i += 4)
        {
            Assert.Equal((Half)1f, pixels[i + 3]);
            for (int channel = 0; channel < 3; channel++)
            {
                float value = (float)pixels[i + channel];
                Assert.True(float.IsFinite(value) && value >= 0f,
                    $"HDR capture contained invalid radiance at channel {i + channel}: {value}.");
            }
        }

        return pixels;
    }

    private static double AssertGhostingBound(
        string backend,
        string scenario,
        ReadOnlySpan<Half> beforeControl,
        ReadOnlySpan<Half> currentControl,
        ReadOnlySpan<Half> temporalCurrent,
        double minimumChange = MinimumChange,
        double maximumGhostRatio = MaximumGhostRatio)
    {
        double change = PrismGpuFixture.MeanAbsoluteRgbDifference(beforeControl, currentControl);
        double residual = PrismGpuFixture.MeanAbsoluteRgbDifference(temporalCurrent, currentControl);
        Assert.True(change > minimumChange,
            $"{backend}: {scenario} failed to produce a measurable current-frame change ({change:G5}).");
        double ratio = residual / change;
        Assert.True(ratio <= maximumGhostRatio,
            $"{backend}: {scenario} ghosting residual {residual:G5} / current-frame change {change:G5} " +
            $"= {ratio:P1}, above the {maximumGhostRatio:P0} limit.");
        return ratio;
    }

    private sealed class Rig(IAibouHost host, RendererSubsystem renderer, IRHIDevice device, uint edgeId) : IDisposable
    {
        public IAibouHost Host { get; } = host;
        public RendererSubsystem Renderer { get; } = renderer;
        public IRHIDevice Device { get; } = device;
        public RenderScene Scene => Renderer.Scene;
        public uint EdgeId { get; } = edgeId;

        public void Dispose() => Host.Dispose();
    }
}
