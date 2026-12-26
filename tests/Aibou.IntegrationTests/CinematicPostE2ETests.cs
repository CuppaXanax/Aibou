using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.Rendering;
using Aibou.Rendering.Materials;
using Aibou.Rendering.PostProcess;
using Aibou.Rendering.Shaders;
using Aibou.UnitTests;
using Xunit;

namespace Aibou.IntegrationTests;

/// <summary>
/// Real D3D12 WARP integration tests for the Cinematic Post Suite (SSR, TAA + Temporal Upscaling, Bokeh DoF, Motion Blur, Bloom, PostProcess).
/// </summary>
[Trait(TestCategory.Name, TestCategory.Gpu)]
[Collection("AllocationGate")]
public sealed class CinematicPostE2ETests
{
    [Fact]
    public void MsaaForwardScene_ResolvesBeforePostProcessing()
    {
        using IAibouHost host = MaterialShaderE2ETests.CreateWarpHost(o =>
        {
            o.MsaaSampleCount = 4;
            o.EnableSsao = false;
            o.EnableProbeGi = false;
            o.EnableSky = false;
        });
        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<ContentManager>();
        renderer.Scene.Camera = MaterialShaderE2ETests.MakeCamera(new Vector3(0, 0, 3), Vector3.Zero);
        var mesh = content.RegisterMesh(MaterialShaderE2ETests.CreateVerticalQuad(1.5f, 1.5f));
        var material = content.RegisterMaterial(new AibouMaterial
        {
            Name = "MsaaForward",
            ShaderTemplate = ShaderLibrary.UnlitTemplateName,
            Vectors = new(StringComparer.OrdinalIgnoreCase)
            {
                [MaterialParameterNames.BaseColor] = new Vector4(0.8f, 0.35f, 0.2f, 1f)
            }
        });
        renderer.Scene.AddInstance(mesh, material, Matrix4x4.Identity);
        host.RunFrames(3);

        Assert.Contains(renderer.RenderGraphPasses, pass => pass.Name == "MainGeometryPass");
        Assert.Contains(renderer.RenderGraphPasses, pass => pass.Name == "TransparentForwardPass");
        Assert.Contains(renderer.RenderGraphPasses, pass => pass.Name == "MsaaResolvePass");
        Assert.Contains(renderer.RenderGraphPasses, pass => pass.Name == "PostProcessPass");
        byte[] image = MaterialShaderE2ETests.ReadBackbuffer(host, out _, out _);
        Assert.Contains(image, pixel => pixel != 0);
    }

    [Fact]
    public void ExplicitSpatialSamplesMoveGeometryEdgesAndRepeatWithoutTemporalJitter()
    {
        using var host = MaterialShaderE2ETests.CreateWarpHost(o =>
        {
            o.EnableFxaa = false;
            o.EnableTaa = false;
            o.EnableMotionBlur = false;
        });
        host.Start();
        var scene = host.Services.GetRequiredService<RendererSubsystem>().Scene;
        var content = host.Services.GetRequiredService<ContentManager>();
        scene.Camera = MaterialShaderE2ETests.MakeCamera(new Vector3(0, 0, 3), Vector3.Zero);
        var mesh = content.RegisterMesh(MaterialShaderE2ETests.CreateVerticalQuad(1.6f, 1.6f));
        var material = content.RegisterMaterial(new AibouMaterial
        {
            Name = "SamplingEdge",
            ShaderTemplate = ShaderLibrary.UnlitTemplateName,
            Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = Vector4.One }
        });
        scene.AddInstance(mesh, material, Matrix4x4.CreateRotationZ(.35f));
        host.RunFrames(6);

        byte[] Draw(float x)
        {
            scene.Camera.ProjectionJitterPixels = new Vector2(x, 0);
            host.Tick(0);
            return MaterialShaderE2ETests.ReadBackbuffer(host, out _, out _);
        }

        byte[] first = Draw(-.25f);
        Assert.False(first.AsSpan().SequenceEqual(Draw(.25f)));
        Assert.True(first.AsSpan().SequenceEqual(Draw(-.25f)));
    }

    [Fact]
    public void CinematicPostPreset_MultiFrameD3D12_RendersValidOutputWithZeroSteadyStateAllocations()
    {
        using IAibouHost host = MaterialShaderE2ETests.CreateWarpHost(o =>
        {
            o.UseCinematicPostPreset();
            o.DofFocusDistance = 3.5f;
            o.DofFocalRange = 4.0f;
        });
        host.Start();

        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<ContentManager>();

        var baseLook = PostProcessProfile.CreateAgXStudio();
        baseLook.ApplyTo(renderer.Scene);
        var animatedLook = new PostProcessCameraOverride
        {
            Profile = PostProcessProfile.CreateHorror(),
            Weight = 0f
        };
        renderer.Scene.PostProcessCameraOverrides[0] = animatedLook;
        renderer.Scene.Camera = MaterialShaderE2ETests.MakeCamera(new Vector3(0f, 1.5f, 4.0f), new Vector3(0f, 0.3f, 0f));
        renderer.Scene.BloomIntensity = 0.25f;

        var quadMesh = content.RegisterMesh(MaterialShaderE2ETests.CreateVerticalQuad(1.6f, 1.6f));
        var floorMat = content.RegisterMaterial(new AibouMaterial
        {
            Name = "CinematicFloor",
            ShaderTemplate = ShaderLibrary.StandardTemplateName,
            Vectors = new(StringComparer.OrdinalIgnoreCase)
            {
                [MaterialParameterNames.BaseColor] = new Vector4(0.35f, 0.45f, 0.6f, 1f),
            }
        });
        var movingMat = content.RegisterMaterial(new AibouMaterial
        {
            Name = "CinematicHero",
            ShaderTemplate = ShaderLibrary.UnlitTemplateName,
            Vectors = new(StringComparer.OrdinalIgnoreCase)
            {
                [MaterialParameterNames.BaseColor] = new Vector4(0.95f, 0.55f, 0.2f, 1f),
                [MaterialParameterNames.Emissive] = new Vector4(1.8f, 0.8f, 0.2f, 0f)
            }
        });

        renderer.Scene.AddInstance(quadMesh, floorMat,
            Matrix4x4.CreateRotationX(-MathF.PI * 0.5f) * Matrix4x4.CreateScale(3f) * Matrix4x4.CreateTranslation(0f, -0.5f, 0f));
        uint movingId = renderer.Scene.AddInstance(quadMesh, movingMat, Matrix4x4.CreateTranslation(-0.4f, 0.4f, 0f));

        // Exercise TAA ping-pong, SSR, DoF, and per-object motion blur across multiple frames with object motion.
        for (int f = 0; f < 6; f++)
        {
            float x = -0.4f + f * 0.16f;
            renderer.Scene.UpdateTransform(movingId, Matrix4x4.CreateTranslation(x, 0.4f, 0f));
            host.RunFrames(1);
        }

        Assert.Contains(renderer.RenderGraphPasses, p => p.Name == "SsrPass");
        Assert.Contains(renderer.RenderGraphPasses, p => p.Name == "TaaPass");
        Assert.Contains(renderer.RenderGraphPasses, p => p.Name == "DepthOfFieldPass");
        Assert.Contains(renderer.RenderGraphPasses, p => p.Name == "MotionBlurPass");
        Assert.Contains(renderer.RenderGraphPasses, p => p.Name == "BloomPass");
        Assert.DoesNotContain(renderer.RenderGraphPasses, p => p.Name == "FxaaPass");

        byte[] baseLookImage = MaterialShaderE2ETests.ReadBackbuffer(host, out uint width, out uint height);
        animatedLook.Weight = 0.5f;
        host.RunFrames(3);
        byte[] transitionImage = MaterialShaderE2ETests.ReadBackbuffer(host, out _, out _);
        animatedLook.Weight = 1f;
        host.RunFrames(3);
        byte[] image = MaterialShaderE2ETests.ReadBackbuffer(host, out _, out _);
        Assert.False(baseLookImage.AsSpan().SequenceEqual(transitionImage),
            "A changing camera override should change the native capture.");
        Assert.False(transitionImage.AsSpan().SequenceEqual(image),
            "The override transition should continue changing toward the second look.");
        Assert.Equal((uint)MaterialShaderE2ETests.Size, width);
        Assert.Equal((uint)MaterialShaderE2ETests.Size, height);
        Assert.Equal(width * height * 4, (uint)image.Length);

        int nonZeroPixels = 0;
        long rgbSum = 0;
        for (int i = 0; i < image.Length; i += 4)
        {
            int sum = image[i] + image[i + 1] + image[i + 2];
            if (sum > 0)
            {
                nonZeroPixels++;
            }

            rgbSum += sum;
        }

        Assert.True(nonZeroPixels > (int)(width * height / 4), $"Expected valid non-zero cinematic output, got only {nonZeroPixels} lit pixels.");
        Assert.True(rgbSum > 0);

        // Warm up and assert strictly 0 B steady-state managed allocations per frame.
        host.RunFrames(30);
        AllocationGate.AssertZeroTotalAllocations(() => host.RunFrames(1));
    }

    [Fact]
    public void TaaTemporalUpscaling_MultiFrameD3D12_UpscalesToFullBackbufferResolution()
    {
        using IAibouHost host = MaterialShaderE2ETests.CreateWarpHost(o =>
        {
            o.InternalWidth = 64;
            o.InternalHeight = 64;
            o.EnableTaa = true;
            o.EnableBloom = true;
        });
        host.Start();

        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<ContentManager>();

        renderer.Scene.Camera = MaterialShaderE2ETests.MakeCamera(new Vector3(0f, 0f, 3f), Vector3.Zero);
        var mesh = content.RegisterMesh(MaterialShaderE2ETests.CreateVerticalQuad(1.5f, 1.5f));
        var mat = content.RegisterMaterial(new AibouMaterial
        {
            Name = "UpscaleQuad",
            ShaderTemplate = ShaderLibrary.UnlitTemplateName,
            Vectors = new(StringComparer.OrdinalIgnoreCase)
            {
                [MaterialParameterNames.BaseColor] = new Vector4(0.2f, 0.8f, 0.9f, 1f),
                [MaterialParameterNames.Emissive] = new Vector4(0.6f, 0.9f, 1.0f, 0f)
            }
        });
        renderer.Scene.AddInstance(mesh, mat, Matrix4x4.Identity);

        host.RunFrames(4);

        Assert.Contains(renderer.RenderGraphPasses, p => p.Name == "TaaPass");
        Assert.DoesNotContain(renderer.RenderGraphPasses, p => p.Name.StartsWith("IntegerUpscalePass", StringComparison.Ordinal));

        byte[] image = MaterialShaderE2ETests.ReadBackbuffer(host, out uint width, out uint height);
        Assert.Equal((uint)MaterialShaderE2ETests.Size, width);
        Assert.Equal((uint)MaterialShaderE2ETests.Size, height);

        var center = MaterialShaderE2ETests.Pixel(image, width, (int)(width / 2), (int)(height / 2));
        Assert.True(center.G > 40 && center.B > 40, $"Expected temporally upscaled cyan quad at center, got {center}.");
    }

    [Fact]
    public void LensArtifacts_D3D12Warp_FollowOffAxisHighlightsAndStayDarkWithoutEnergy()
    {
        using var host = MaterialShaderE2ETests.CreateWarpHost(o =>
        {
            o.EnableFxaa = false;
            o.EnableTaa = false;
            o.EnableBloom = false;
            o.EnableSky = false;
            o.EnableSsao = false;
            o.EnableProbeGi = false;
        });
        host.Start();

        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<ContentManager>();
        renderer.Scene.Camera = MaterialShaderE2ETests.MakeCamera(new Vector3(0f, 0f, 3f), Vector3.Zero);
        var mesh = content.RegisterMesh(MaterialShaderE2ETests.CreateVerticalQuad(0.65f, 0.65f));
        var material = content.RegisterMaterial(new AibouMaterial
        {
            Name = "LensArtifactHighlight",
            ShaderTemplate = ShaderLibrary.UnlitTemplateName,
            Vectors = new(StringComparer.OrdinalIgnoreCase)
            {
                [MaterialParameterNames.BaseColor] = new Vector4(4f, 2f, 0.5f, 1f),
                [MaterialParameterNames.Emissive] = new Vector4(8f, 4f, 1f, 0f)
            }
        });
        uint highlight = renderer.Scene.AddInstance(mesh, material, Matrix4x4.CreateTranslation(-0.8f, 0f, 0f));
        host.RunFrames(3);

        byte[] Capture(bool artifactsEnabled)
        {
            renderer.Scene.LensFlareIntensity = artifactsEnabled ? 2f : 0f;
            host.Tick(0);
            return MaterialShaderE2ETests.ReadBackbuffer(host, out _, out _);
        }

        byte[] leftBase = Capture(artifactsEnabled: false);
        byte[] leftArtifacts = Capture(artifactsEnabled: true);
        renderer.Scene.UpdateTransform(highlight, Matrix4x4.CreateTranslation(0.8f, 0f, 0f));
        byte[] rightBase = Capture(artifactsEnabled: false);
        byte[] rightArtifacts = Capture(artifactsEnabled: true);

        byte[] leftResponse = DifferenceMask(leftBase, leftArtifacts);
        byte[] rightResponse = DifferenceMask(rightBase, rightArtifacts);
        Assert.Contains((byte)1, leftResponse);
        Assert.Contains((byte)1, rightResponse);
        Assert.False(leftResponse.AsSpan().SequenceEqual(rightResponse),
            "The flare response should follow the highlight rather than remain fixed at screen center.");

        renderer.Scene.RemoveInstance(highlight);
        byte[] darkBase = Capture(artifactsEnabled: false);
        byte[] darkArtifacts = Capture(artifactsEnabled: true);
        Assert.True(darkBase.AsSpan().SequenceEqual(darkArtifacts),
            "A dark frame must not generate a flare or dirt response.");
    }

    private static byte[] DifferenceMask(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b)
    {
        Assert.Equal(a.Length, b.Length);
        var result = new byte[a.Length / 4];
        for (int pixel = 0, offset = 0; offset < a.Length; pixel++, offset += 4)
        {
            if (a[offset] != b[offset] || a[offset + 1] != b[offset + 1] || a[offset + 2] != b[offset + 2])
            {
                result[pixel] = 1;
            }
        }

        return result;
    }
}
