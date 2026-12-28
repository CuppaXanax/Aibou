using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.GameTest.Rendering;
using Aibou.Rendering;
using Aibou.Rendering.Lighting;
using Aibou.Rendering.Shaders;
using Aibou.RHI;
using Aibou.RHI.Vulkan;
using Xunit;
using Xunit.Abstractions;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
[Collection("AllocationGate")]
public sealed class HybridReflectionGpuTests(ITestOutputHelper output)
{
    private const int Width = 192;
    private const int Height = 144;

    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void MirrorTracksCardBeyondScreenThenReturnsToLocalProbe(string backend)
    {
        var (available, detail) = PrismGpuFixture.ProbeBackend(backend);
        if (!available)
        {
            throw Xunit.Sdk.SkipException.ForSkip($"{backend} unavailable: {detail}");
        }
        CaptureTransition(backend, false);
        CaptureTransition(backend, true);
    }

    private void CaptureTransition(string backend, bool requestRays)
    {
        using var host = PrismGpuFixture.CreateHost(backend, Width, Height, options =>
        {
            options.EnableSky = false;
            options.EnableHybridReflections = true;
            options.AddPathTracing();
            options.HybridReflectionRayQueries = requestRays;
            options.SsrIntensity = 1f;
            options.SsrMaxDistance = 10f;
            options.RtShadowBias = 0.01f;
        });
        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<ContentManager>();
        var device = renderer.RHIDevice;
        bool rays = requestRays && device.Capabilities.SupportsRayTracing && device is IRHIRayTracingCapability;
        Assert.Contains(renderer.RenderGraphPasses, p => p.Name == "HybridReflectionResolvePass");
        var scene = renderer.Scene;
        PrismGpuFixture.ConfigureCamera(renderer, Width, Height, 4f);
        scene.Camera.Position = new Vector3(0f, 0.8f, 4f);
        scene.SunLight.Intensity = 0f;
        scene.SunLight.CastsShadows = false;
        scene.ReflectionProbes.Add(new ReflectionProbe(Vector3.Zero, 8f, Vector3.UnitZ * 2f, Vector3.UnitZ * 2f));
        var mirror = content.RegisterMaterial(new AibouMaterial
        {
            Name = "Dark polished floor", ShaderTemplate = ShaderLibrary.StandardTemplateName,
            Scalars = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.Roughness] = 0.06f },
            Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = new Vector4(0, 0, 0, 1) }
        });
        var red = content.RegisterMaterial(new AibouMaterial
        {
            Name = "Red luminous card", ShaderTemplate = ShaderLibrary.UnlitTemplateName,
            Vectors = new(StringComparer.OrdinalIgnoreCase)
            {
                [MaterialParameterNames.BaseColor] = new Vector4(1, 0, 0, 1),
                [MaterialParameterNames.Emissive] = new Vector4(3, 0, 0, 0)
            }
        });
        scene.AddInstance(content.RegisterMesh(MaterialShaderE2ETests.CreateVerticalQuad(12, 12)), mirror,
            Matrix4x4.CreateRotationX(-MathF.PI * 0.5f));
        uint card = scene.AddInstance(content.RegisterMesh(MaterialShaderE2ETests.CreateVerticalQuad(1.3f, 0.6f)),
            red, Matrix4x4.CreateTranslation(0, 0.45f, -2));
        host.RunFrames(4);
        var visible = PrismGpuFixture.Capture(renderer, host).ToArray();
        // With a 50 mm lens and 24 mm sensor height the mirrored card center projects to v=0.517.
        float screen = RedMinusBlue(visible, 0.517f);
        Assert.True(screen > 0.08f, $"Expected the visible red card in the floor, got R-B={screen}.");
        if (requestRays && Environment.GetEnvironmentVariable("AIBOU_CREATIVE_CAPTURES") is { Length: > 0 } directory)
        {
            Directory.CreateDirectory(directory);
            byte[] rgba = MaterialShaderE2ETests.ReadBackbuffer(host, out uint w, out uint h);
            new GameTestFrameCapture(w, h, rgba).SavePng(Path.Combine(directory, $"hybrid-reflections-{backend}.png"));
        }

        // The lower edge now projects above the top of the frame, but the mirror image is still on the floor.
        Assert.True(scene.UpdateTransform(card, Matrix4x4.CreateTranslation(0, 1.5f, -2)));
        var hidden = PrismGpuFixture.Capture(renderer, host).ToArray();
        float offscreen = RedMinusBlue(hidden, 0.855f);
        Assert.True(RedMinusBlue(hidden, 0.517f) < -0.05f, "Stale reflected card after disocclusion.");
        Assert.True(rays ? offscreen > 0.05f : offscreen < -0.05f, $"rays={rays}: offscreen R-B={offscreen}.");
        Assert.True(scene.RemoveInstance(card));
        float probe = RedMinusBlue(PrismGpuFixture.Capture(renderer, host).Span, 0.855f);
        Assert.True(probe < -0.05f, $"Expected blue probe on a miss, got R-B={probe}.");
        scene.ReflectionProbes.Clear();
        float ambient = RedMinusBlue(PrismGpuFixture.Capture(renderer, host).Span, 0.855f);
        Assert.True(ambient > probe + 0.05f, "Removing the local environment must remove its blue reflection.");
        output.WriteLine($"{backend}: rays={rays}, screen={screen}, offscreen={offscreen}, probe={probe}, empty={ambient}");
        if (device is VulkanRHIDevice vulkan)
        {
            Assert.Equal(0, vulkan.ValidationErrorCount);
        }
    }

    private static float RedMinusBlue(ReadOnlySpan<Half> pixels, float v)
    {
        int row = (int)(Height * v);
        float sum = 0;
        for (int y = row - 3; y <= row + 3; y++)
        {
            for (int x = Width / 2 - 6; x <= Width / 2 + 6; x++)
            {
                int index = (y * Width + x) * 4;
                sum += (float)pixels[index] - (float)pixels[index + 2];
            }
        }
        return sum / 91f;
    }
}
