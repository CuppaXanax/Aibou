using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.Rendering;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Shaders;
using Aibou.RHI;
using Aibou.UnitTests;
using Xunit;
using Xunit.Abstractions;

namespace Aibou.IntegrationTests;

/// <summary>
/// Real D3D12 WARP end-to-end tests for DXR 1.1 BLAS/TLAS construction, inline RayQuery shadows and reflections,
/// pixel-level occlusion verification, and zero steady-state managed allocations.
/// </summary>
[Trait(TestCategory.Name, TestCategory.Gpu)]
[Collection("AllocationGate")]
public sealed class RayTracingE2ETests(ITestOutputHelper output)
{
    [Fact]
    public void RayTracedShadowsAndReflections_D3D12Warp_DarkensOccludedPixelsWithZeroSteadyStateAllocations()
    {
        // First render baseline (RT shadows OFF) and compare against RT shadows ON on the exact same scene.
        byte[]? baselineImage = RenderOccluderScene(enableRtShadows: false, enableRtReflections: false, out bool supported, out int tier, out uint width, out uint height, out _);
        output.WriteLine($"Detected D3D12 WARP RayTracingTier={tier}, SupportsRayTracing={supported}");

        if (!supported)
        {
            output.WriteLine("Skipping DXR 1.1 pixel assertion because the host OS WARP adapter reports RayTracingTier < 1.");
            return;
        }

        Assert.NotNull(baselineImage);

        byte[]? rtShadowsImage = RenderOccluderScene(enableRtShadows: true, enableRtReflections: false, out _, out _, out uint rtW, out uint rtH, out bool hadShadowPass);
        Assert.NotNull(rtShadowsImage);
        Assert.True(hadShadowPass, "Expected RayTracedShadowsPass to be active when SupportsRayTracing is true.");
        Assert.Equal(width, rtW);
        Assert.Equal(height, rtH);

        // Measure average brightness in the center patch (directly beneath the floating occluder box)
        // vs outer lit ground pixels, and compare RT-on vs baseline + negative control (RT-on without occluder).
        double baselineCenterLuma = SamplePatchLuma(baselineImage!, width, height, 0.44f, 0.56f, 0.48f, 0.60f);
        double baselineOuterLitLuma = SamplePatchLuma(baselineImage!, width, height, 0.10f, 0.22f, 0.48f, 0.60f);
        double rtCenterLuma = SamplePatchLuma(rtShadowsImage!, width, height, 0.44f, 0.56f, 0.48f, 0.60f);
        double rtOuterLitLuma = SamplePatchLuma(rtShadowsImage!, width, height, 0.10f, 0.22f, 0.48f, 0.60f);

        byte[]? baselineNoOccluderImage = RenderOccluderScene(enableRtShadows: false, enableRtReflections: false, out _, out _, out _, out _, out _, includeOccluder: false);
        Assert.NotNull(baselineNoOccluderImage);
        double baselineNoOccluderCenterLuma = SamplePatchLuma(baselineNoOccluderImage!, width, height, 0.44f, 0.56f, 0.48f, 0.60f);

        byte[]? rtNoOccluderImage = RenderOccluderScene(enableRtShadows: true, enableRtReflections: false, out _, out _, out _, out _, out _, includeOccluder: false);
        Assert.NotNull(rtNoOccluderImage);
        double rtNoOccluderCenterLuma = SamplePatchLuma(rtNoOccluderImage!, width, height, 0.44f, 0.56f, 0.48f, 0.60f);

        output.WriteLine($"Center luma baseline={baselineCenterLuma:F2}, RT-shadowed={rtCenterLuma:F2} | NoOccluder baseline={baselineNoOccluderCenterLuma:F2}, RT={rtNoOccluderCenterLuma:F2} | Outer baseline={baselineOuterLitLuma:F2}, RT={rtOuterLitLuma:F2}");

        Assert.True(Math.Abs(baselineOuterLitLuma - rtOuterLitLuma) < 1.0,
            $"Expected unoccluded outer lit ground with RT ON ({rtOuterLitLuma:F2}) to match baseline ({baselineOuterLitLuma:F2}).");
        Assert.True(Math.Abs(baselineNoOccluderCenterLuma - rtNoOccluderCenterLuma) < 1.0,
            $"Expected RT shadows ON without occluder ({rtNoOccluderCenterLuma:F2}) to match no-occluder baseline ({baselineNoOccluderCenterLuma:F2}).");
        Assert.True(rtOuterLitLuma > rtCenterLuma + 5.0,
            $"Expected RT-shadowed ground under occluder ({rtCenterLuma:F2}) to be measurably darker than lit ground ({rtOuterLitLuma:F2}).");
        Assert.True(baselineCenterLuma > rtCenterLuma + 5.0,
            $"Expected RT shadows ON ({rtCenterLuma:F2}) to darken the occluded patch compared to baseline ({baselineCenterLuma:F2}).");

        // Now verify BOTH RT shadows + RT reflections together with strictly 0 B steady-state allocations.
        using IAibouHost combinedHost = MaterialShaderE2ETests.CreateWarpHost(o =>
        {
            o.EnableSky = false;
            o.EnableSsao = false;
            o.EnableProbeGi = false;
            o.EnableRayTracedShadows = true;
            o.EnableRayTracedReflections = true;
            o.AddPathTracing();
            o.RtReflectionIntensity = 0.5f;
        });
        combinedHost.Start();
        SetupOccluderScene(combinedHost);

        var combinedRenderer = combinedHost.Services.GetRequiredService<RendererSubsystem>();
        Assert.Contains(combinedRenderer.RenderGraphPasses, p => p.Name == "RayTracedShadowsPass");
        Assert.Contains(combinedRenderer.RenderGraphPasses, p => p.Name == "RayTracedReflectionsPass");

        combinedHost.RunFrames(15);
        AllocationGate.AssertZeroTotalAllocations(() => combinedHost.RunFrames(1));
    }

    private static byte[]? RenderOccluderScene(
        bool enableRtShadows,
        bool enableRtReflections,
        out bool supportsRayTracing,
        out int rayTracingTier,
        out uint width,
        out uint height,
        out bool hasShadowPass,
        bool includeOccluder = true)
    {
        using IAibouHost host = MaterialShaderE2ETests.CreateWarpHost(o =>
        {
            o.EnableSky = false;
            o.EnableSsao = false;
            o.EnableProbeGi = false;
            // Keep the ground beyond the cascades: raster already shadows this patch otherwise, leaving nothing to remove.
            o.ShadowDistance = 3f;
            o.EnableRayTracedShadows = enableRtShadows;
            o.EnableRayTracedReflections = enableRtReflections;
        });
        host.Start();

        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var device = renderer.RHIDevice;
        supportsRayTracing = device.Capabilities.SupportsRayTracing;
        rayTracingTier = device.Capabilities.RayTracingTier;
        hasShadowPass = renderer.RenderGraphPasses.Any(p => p.Name == "RayTracedShadowsPass");

        if (!supportsRayTracing)
        {
            width = 0;
            height = 0;
            return null;
        }

        SetupOccluderScene(host, includeOccluder);
        host.RunFrames(4);
        return MaterialShaderE2ETests.ReadBackbuffer(host, out width, out height);
    }

    private static void SetupOccluderScene(IAibouHost host, bool includeOccluder = true)
    {
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<ContentManager>();

        // Camera looking down at a wide ground plane; occluder floats high above center (outside camera view, directly under the sun).
        renderer.Scene.Camera = MaterialShaderE2ETests.MakeCamera(new Vector3(0f, 3.5f, 5.5f), new Vector3(0f, 0f, 0f));
        renderer.Scene.SunLight = new DirectionalLight
        {
            Direction = Vector3.Normalize(new Vector3(0.0f, -1.0f, 0.0f)),
            Color = new Vector3(1.0f, 1.0f, 1.0f),
            Intensity = 2.5f,
            CastsShadows = true,
            // Point raster shadow map far away so raster shadows do not mask the RT shadow delta check.
            LightViewProjection = Matrix4x4.CreateLookAt(new Vector3(500f, 500f, 500f), new Vector3(500f, 490f, 500f), Vector3.UnitZ)
                * Matrix4x4.CreateOrthographic(4f, 4f, 0.5f, 20f)
        };

        var planeMesh = content.RegisterMesh(MaterialShaderE2ETests.CreateVerticalQuad(12.0f, 12.0f));
        var occluderMesh = content.RegisterMesh(MaterialShaderE2ETests.CreateVerticalQuad(1.8f, 1.8f));

        var groundMat = content.RegisterMaterial(new AibouMaterial
        {
            Name = "RtGround",
            ShaderTemplate = ShaderLibrary.StandardTemplateName,
            Vectors = new(StringComparer.OrdinalIgnoreCase)
            {
                [MaterialParameterNames.BaseColor] = new Vector4(0.85f, 0.85f, 0.85f, 1f),
            }
        });
        var occluderMat = content.RegisterMaterial(new AibouMaterial
        {
            Name = "RtOccluder",
            ShaderTemplate = ShaderLibrary.StandardTemplateName,
            Vectors = new(StringComparer.OrdinalIgnoreCase)
            {
                [MaterialParameterNames.BaseColor] = new Vector4(0.8f, 0.25f, 0.2f, 1f),
            }
        });

        // Ground plane at y = 0 facing +Y
        renderer.Scene.AddInstance(planeMesh, groundMat,
            Matrix4x4.CreateRotationX(-MathF.PI * 0.5f));

        // Floating horizontal occluder at y = 4.5 directly above (0, 0, 0), casting an RT shadow onto the center of the ground plane.
        if (includeOccluder)
        {
            renderer.Scene.AddInstance(occluderMesh, occluderMat,
                Matrix4x4.CreateRotationX(-MathF.PI * 0.5f) * Matrix4x4.CreateTranslation(0f, 4.5f, 0f));
        }
    }

    private static double SamplePatchLuma(byte[] rgba, uint width, uint height, float u0, float u1, float v0, float v1)
    {
        int x0 = Math.Clamp((int)(u0 * width), 0, (int)width - 1);
        int x1 = Math.Clamp((int)(u1 * width), x0 + 1, (int)width);
        int y0 = Math.Clamp((int)(v0 * height), 0, (int)height - 1);
        int y1 = Math.Clamp((int)(v1 * height), y0 + 1, (int)height);

        double sum = 0.0;
        int count = 0;
        for (int y = y0; y < y1; y++)
        {
            for (int x = x0; x < x1; x++)
            {
                int idx = (y * (int)width + x) * 4;
                sum += 0.2126 * rgba[idx] + 0.7152 * rgba[idx + 1] + 0.0722 * rgba[idx + 2];
                count++;
            }
        }

        return count > 0 ? sum / count : 0.0;
    }
}
