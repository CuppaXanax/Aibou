using System.Numerics;
using Aibou.Core.Deformation;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Rendering;
using Aibou.Rendering.Materials;
using Aibou.Rendering.RenderGraph;
using Aibou.RHI;
using Aibou.RHI.D3D12;
using Xunit;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
[Collection("AllocationGate")]
public sealed class WaveCutoutSurfaceE2ETests
{
    private const uint Size = 128;

    private sealed class WaveDeformationProvider : IDeformationProvider
    {
        private readonly Matrix4x4[][] _bones =
        [
            [Matrix4x4.CreateTranslation(0.2f, 0f, 0f)],
            [],
            [Matrix4x4.CreateTranslation(0.2f, 0f, 0f)]
        ];

        private readonly float[][] _morphs = [[], [1f], [1f]];

        public bool TryGetDeformation(DeformationHandle handle, out DeformationFrameData data)
        {
            int index = (int)handle.Value - 1;
            if ((uint)index >= (uint)_bones.Length)
            {
                data = default;
                return false;
            }

            data = new DeformationFrameData(
                _bones[index],
                _bones[index],
                _morphs[index],
                _morphs[index],
                new BoundingSphere(Vector3.Zero, 2f),
                1);
            return true;
        }
    }

    private sealed class MotionVectorProbe : IRenderPass
    {
        private RenderGraphResourceId _motionVectors;

        public string Name => "WaveCutoutMotionVectorProbe";
        public RenderPassStage Stage => RenderPassStage.PostProcess;
        public int Order => 100;
        public RHITextureHandle Texture { get; private set; }

        public void Setup(RenderGraphBuilder builder)
        {
            _motionVectors = builder.FindTexture("MotionVectors");
            Assert.True(_motionVectors.IsValid, "The standard geometry pass must provide motion vectors.");
            builder.UseTexture(_motionVectors, RHIResourceState.ShaderResource);
        }

        public void Execute(RenderGraphContext context) => Texture = context.GetTexture(_motionVectors);
    }

    private sealed class FrameTimeProbe : IEngineSubsystem
    {
        public string Name => "WaveCutoutFrameTimeProbe";
        public int ExecutionOrder => 99;
        public double TimeSeconds { get; private set; }

        public void Initialize(IAibouServiceProvider services) { }
        public void Tick(FrameContext context) => TimeSeconds = context.TotalTimeSeconds;
        public void Shutdown() { }
        public void Dispose() { }
    }

    [Fact]
    public void WaveSurface_CutoutMatchesColorAndDepthAcrossStaticSkinnedMorphedAndCombinedMeshes()
    {
        using IAibouHost host = AibouHostBuilder.Create()
            .UseD3D12RHI(options =>
            {
                options.InitialWidth = Size;
                options.InitialHeight = Size;
                options.AdapterPreference = RHIAdapterPreference.Software;
            })
            .AddSingleton<IDeformationProvider>(new WaveDeformationProvider())
            .AddContentSystem()
            .AddStandard3DRenderer(options =>
            {
                options.Width = Size;
                options.Height = Size;
                options.ShadowMapSize = 128;
                options.EnableDepthPrePass = true;
                options.EnableTemporalJitter = false;
                options.EnableSky = false;
                options.EnableSsao = false;
                options.EnableProbeGi = false;
                options.EnableBloom = false;
                options.EnableFxaa = false;
            })
            .Build();

        host.Start();
        var content = host.Services.GetRequiredService<ContentManager>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        renderer.Materials!.RegisterSurface(WaveCutoutShader.Surface, WaveCutoutShader.Module);
        renderer.Scene.Camera = MaterialShaderE2ETests.MakeCamera(new Vector3(0f, 0f, 5f), Vector3.Zero);
        renderer.Scene.Tonemap = TonemapMode.None;
        renderer.Scene.OutputEncoding = OutputEncoding.Passthrough;
        renderer.Scene.SunLight = new DirectionalLight
        {
            Direction = -Vector3.UnitZ,
            Color = Vector3.One,
            Intensity = 1f,
            CastsShadows = false
        };
        renderer.Scene.Sky.SkyIntensity = 0f;
        renderer.Scene.Sky.IblIntensity = 0f;

        var surface = content.RegisterMaterial(new AibouMaterial
        {
            Name = "WaveCutout",
            ShaderSurfaceContractId = WaveCutoutShader.Surface.ContractAssetId,
            ShaderSurfaceId = WaveCutoutShader.Surface.SurfaceId,
            AlphaCutoff = 0.5f,
            Vectors = { [MaterialParameterNames.BaseColor] = new Vector4(0.9f, 0.2f, 0.1f, 1f) }
        });
        var backing = content.RegisterMaterial(new AibouMaterial
        {
            Name = "WaveBacking",
            ShadingModel = MaterialShadingModel.Unlit,
            Vectors = { [MaterialParameterNames.BaseColor] = new Vector4(0.05f, 0.15f, 0.9f, 1f) }
        });

        (string Name, float X, float Y, bool Skinned, bool Morphed, DeformationHandle Deformation)[] cases =
        [
            ("static", -1.05f, 0.65f, false, false, default),
            ("skinned", 1.05f, 0.65f, true, false, new DeformationHandle(1)),
            ("morphed", -1.05f, -0.65f, false, true, new DeformationHandle(2)),
            ("combined", 1.05f, -0.65f, true, true, new DeformationHandle(3))
        ];

        foreach ((string name, float x, float y, bool skinned, bool morphed, DeformationHandle deformation) in cases)
        {
            var mesh = content.RegisterMesh(CreateMesh(skinned, morphed));
            var backMesh = content.RegisterMesh(MaterialShaderE2ETests.CreateVerticalQuad(0.9f, 0.55f));
            Matrix4x4 transform = Matrix4x4.CreateTranslation(x, y, 0f);
            renderer.Scene.AddInstance(backMesh, backing, Matrix4x4.CreateTranslation(x, y, -0.2f));
            renderer.Scene.AddInstance(mesh, surface, transform, deformation: deformation);
        }

        host.RunFrames(4);
        byte[] rgba = MaterialShaderE2ETests.ReadBackbuffer(host, out uint width, out uint height);
        Assert.Equal(Size, width);
        Assert.Equal(Size, height);

        foreach (var testCase in cases)
        {
            float time = 4f / 60f;
            float translation = (testCase.Skinned ? 0.2f : 0f)
                + (testCase.Morphed ? 0.12f : 0f)
                + TemporalShift(time);
            float holeUv = 0.25f;
            float solidUv = 0.7f;
            var holePosition = MaterialShaderE2ETests.ProjectWorldToPixel(
                renderer.Scene.Camera,
                new Vector3(
                    testCase.X + translation + (holeUv - 0.5f) * 0.9f
                        + SpatialOffsetAtCenter(holeUv),
                    testCase.Y,
                    -0.1f),
                width,
                height);
            var solidPosition = MaterialShaderE2ETests.ProjectWorldToPixel(
                renderer.Scene.Camera,
                new Vector3(
                    testCase.X + translation + (solidUv - 0.5f) * 0.9f
                        + SpatialOffsetAtCenter(solidUv),
                    testCase.Y,
                    -0.1f),
                width,
                height);
            var hole = MaterialShaderE2ETests.Pixel(rgba, width, holePosition.X, holePosition.Y);
            var solid = MaterialShaderE2ETests.Pixel(rgba, width, solidPosition.X, solidPosition.Y);

            Assert.True(hole.B > hole.R + 30,
                $"{testCase.Name}: coverage hole should reveal the blue depth-tested backing at {holePosition}, got {hole}.");
            Assert.True(solid.R > solid.B + 30,
                $"{testCase.Name}: covered pixels should retain the red surface at {solidPosition}, got {solid}.");

            float modifierOffset = SpatialOffsetOnRightAtY(0.15f);
            // This point is beyond the un-morphed edge but within the 0.12-unit morph expansion.
            float edgeProbeOffset = testCase.Morphed
                ? 0.5f
                : 0.45f + modifierOffset - 0.04f;
            var displacedPosition = MaterialShaderE2ETests.ProjectWorldToPixel(
                renderer.Scene.Camera,
                new Vector3(
                    testCase.X + translation + edgeProbeOffset,
                    testCase.Y + 0.15f,
                    0f),
                width,
                height);
            var displaced = MaterialShaderE2ETests.Pixel(rgba, width, displacedPosition.X, displacedPosition.Y);
            Assert.True(displaced.R > displaced.B + 30,
                $"{testCase.Name}: the expected displaced silhouette extension should remain visible at " +
                $"{displacedPosition}, got {displaced}.");
        }

        uint boundsProbe = renderer.Scene.AddInstance(
            content.RegisterMesh(CreateMesh(skinned: false, morphed: false)),
            surface,
            Matrix4x4.CreateTranslation(-3.35f, 0f, 0f));
        host.RunFrames(2);
        rgba = MaterialShaderE2ETests.ReadBackbuffer(host, out width, out height);
        float boundsProbeTime = 6f / 60f;
        var outsideOriginalBounds = MaterialShaderE2ETests.ProjectWorldToPixel(
            renderer.Scene.Camera,
            new Vector3(-3.35f + 0.45f + SpatialOffsetOnRightAtY(0.15f)
                + TemporalShift(boundsProbeTime) - 0.06f, 0.15f, 0f),
            width,
            height);
        var expandedBoundsPixel = MaterialShaderE2ETests.Pixel(
            rgba, width, outsideOriginalBounds.X, outsideOriginalBounds.Y);
        Assert.True(expandedBoundsPixel.R > expandedBoundsPixel.B + 30,
            $"A vertex displaced beyond its original mesh bounds should survive culling at " +
            $"{outsideOriginalBounds}, got {expandedBoundsPixel}.");
        Assert.True(renderer.Scene.RemoveInstance(boundsProbe));
    }

    [Fact]
    public void WaveSurface_MotionVectorsMatchIndependentProjection_AndTemporalHistoryCanReset()
    {
        var motionProbe = new MotionVectorProbe();
        using var frameTime = new FrameTimeProbe();
        using IAibouHost host = AibouHostBuilder.Create()
            .UseD3D12RHI(options =>
            {
                options.InitialWidth = Size;
                options.InitialHeight = Size;
                options.AdapterPreference = RHIAdapterPreference.Software;
            })
            .AddSubsystem(_ => frameTime)
            .AddSingleton<IRenderPass>(motionProbe)
            .AddContentSystem()
            .AddStandard3DRenderer(options =>
            {
                options.Width = Size;
                options.Height = Size;
                options.ShadowMapSize = 128;
                options.EnableTaa = true;
                options.EnableTemporalJitter = false;
                options.EnableMotionBlur = false;
                options.EnableSky = false;
                options.EnableSsao = false;
                options.EnableProbeGi = false;
                options.EnableBloom = false;
                options.EnableFxaa = false;
            })
            .Build();

        host.Start();
        var content = host.Services.GetRequiredService<ContentManager>();
        var device = host.Services.GetRequiredService<IRHIDevice>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        renderer.Materials!.RegisterSurface(WaveCutoutShader.Surface, WaveCutoutShader.Module);
        renderer.Scene.Camera = MaterialShaderE2ETests.MakeCamera(new Vector3(0f, 0f, 5f), Vector3.Zero);
        renderer.Scene.Tonemap = TonemapMode.None;
        renderer.Scene.OutputEncoding = OutputEncoding.Passthrough;
        renderer.Scene.SunLight.CastsShadows = false;
        renderer.Scene.Sky.SkyIntensity = 0f;
        renderer.Scene.Sky.IblIntensity = 0f;
        var material = content.RegisterMaterial(new AibouMaterial
        {
            Name = "WaveMotion",
            ShaderSurfaceContractId = WaveCutoutShader.Surface.ContractAssetId,
            ShaderSurfaceId = WaveCutoutShader.Surface.SurfaceId,
            AlphaCutoff = 0f,
            Vectors = { [MaterialParameterNames.BaseColor] = new Vector4(0.9f, 0.2f, 0.1f, 1f) }
        });
        host.RunFrames(3);
        byte[] emptyImage = MaterialShaderE2ETests.ReadBackbuffer(host, out _, out _);
        var mesh = content.RegisterMesh(CreateTemporalMotionMesh());
        uint instance = renderer.Scene.AddInstance(
            mesh, material, Matrix4x4.Identity);
        host.RunFrames(1, fixedDeltaTimeSeconds: 0.0);
        double previousTime = frameTime.TimeSeconds;
        host.RunFrames(1, fixedDeltaTimeSeconds: 0.75);
        double currentTime = frameTime.TimeSeconds;
        Assert.InRange(currentTime - previousTime, 0.749999, 0.750001);

        byte[] motionPixels = new byte[Size * Size * 4];
        Assert.True(motionProbe.Texture.IsValid, "The motion-vector probe did not capture the geometry target.");
        Assert.True(device.TryReadbackTexture2D(
            motionProbe.Texture, motionPixels, out uint motionWidth, out uint motionHeight));
        Assert.Equal(Size, motionWidth);
        Assert.Equal(Size, motionHeight);

        Vector3 previousLocalPoint = new(
            0.2f + TemporalShift(previousTime), 0f, 0f);
        Vector3 currentLocalPoint = new(
            0.2f + TemporalShift(currentTime), 0f, 0f);
        Vector4 previousClip = Vector4.Transform(
            new Vector4(previousLocalPoint, 1f),
            renderer.Scene.Camera.ViewProjectionMatrix);
        Vector4 currentClip = Vector4.Transform(
            new Vector4(currentLocalPoint, 1f),
            renderer.Scene.Camera.ViewProjectionMatrix);
        float expectedMotionX = 0.5f *
            (currentClip.X / currentClip.W - previousClip.X / previousClip.W);
        float expectedMotionY = 0.5f *
            (currentClip.Y / currentClip.W - previousClip.Y / previousClip.W);
        var currentPixel = MaterialShaderE2ETests.ProjectWorldToPixel(
            renderer.Scene.Camera, currentLocalPoint, motionWidth, motionHeight);
        int motionOffset = (currentPixel.Y * (int)motionWidth + currentPixel.X) * 4;
        float actualMotionX = (float)BitConverter.ToHalf(motionPixels, motionOffset);
        float actualMotionY = (float)BitConverter.ToHalf(motionPixels, motionOffset + 2);
        Assert.InRange(actualMotionX, expectedMotionX - 0.01f, expectedMotionX + 0.01f);
        Assert.InRange(actualMotionY, expectedMotionY - 0.005f, expectedMotionY + 0.005f);
        Assert.True(MathF.Abs(expectedMotionX) > 0.015f,
            $"The controlled time step should move a stationary vertex enough to exercise prior-time evaluation: {expectedMotionX}.");
        Assert.Contains(renderer.RenderGraphPasses, pass => pass.Name == "TaaPass");

        byte[] movedImage = MaterialShaderE2ETests.ReadBackbuffer(host, out uint imageWidth, out _);
        var movedPixel = MaterialShaderE2ETests.Pixel(movedImage, imageWidth, currentPixel.X, currentPixel.Y);
        Assert.True(movedPixel.R > movedPixel.B + 30,
            $"TAA should retain the moving surface at its projected current position, got {movedPixel}.");

        renderer.Scene.ResetMotionHistory();
        host.RunFrames(1);
        Assert.True(device.TryReadbackTexture2D(
            motionProbe.Texture, motionPixels, out _, out _));
        float resetMotionX = (float)BitConverter.ToHalf(motionPixels, motionOffset);
        Assert.InRange(resetMotionX, -0.005f, 0.005f);

        renderer.Scene.RemoveInstance(instance);
        host.RunFrames(2);
        renderer.Resize(96, 96);
        host.RunFrames(1);
        renderer.Resize(Size, Size);
        host.RunFrames(1);
        byte[] resetImage = MaterialShaderE2ETests.ReadBackbuffer(host, out imageWidth, out _);
        var resetPixel = MaterialShaderE2ETests.Pixel(resetImage, imageWidth, currentPixel.X, currentPixel.Y);
        var background = MaterialShaderE2ETests.Pixel(emptyImage, imageWidth, currentPixel.X, currentPixel.Y);
        Assert.InRange(Math.Abs(resetPixel.R - background.R), 0, 4);
        Assert.InRange(Math.Abs(resetPixel.G - background.G), 0, 4);
        Assert.InRange(Math.Abs(resetPixel.B - background.B), 0, 4);
    }

    [Fact]
    public void WaveSurface_CoverageChangesTheLiveShadowSilhouette()
    {
        using IAibouHost host = AibouHostBuilder.Create()
            .UseD3D12RHI(options =>
            {
                options.InitialWidth = Size;
                options.InitialHeight = Size;
                options.AdapterPreference = RHIAdapterPreference.Software;
            })
            .AddSingleton<IDeformationProvider>(new WaveDeformationProvider())
            .AddContentSystem()
            .AddStandard3DRenderer(options =>
            {
                options.Width = Size;
                options.Height = Size;
                options.ShadowMapSize = 128;
                options.EnableTemporalJitter = false;
                options.EnableSky = false;
                options.EnableSsao = false;
                options.EnableProbeGi = false;
                options.EnableBloom = false;
                options.EnableFxaa = false;
            })
            .Build();
        host.Start();
        var content = host.Services.GetRequiredService<ContentManager>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        renderer.Materials!.RegisterSurface(WaveCutoutShader.Surface, WaveCutoutShader.Module);
        renderer.Scene.Camera = MaterialShaderE2ETests.MakeCamera(new Vector3(0f, 0f, 6f), Vector3.Zero);
        renderer.Scene.Tonemap = TonemapMode.None;
        renderer.Scene.OutputEncoding = OutputEncoding.Passthrough;
        renderer.Scene.SunLight = new DirectionalLight
        {
            Direction = Vector3.Normalize(new Vector3(-0.85f, 0f, -0.5f)),
            Color = Vector3.One,
            Intensity = 2f,
            CastsShadows = true
        };
        renderer.Scene.Sky.SkyIntensity = 0f;
        renderer.Scene.Sky.IblIntensity = 0f;

        var receiver = content.RegisterMaterial(new AibouMaterial
        {
            Name = "WaveShadowReceiver",
            Vectors = { [MaterialParameterNames.BaseColor] = new Vector4(0.65f, 0.65f, 0.65f, 1f) }
        });
        var cutout = content.RegisterMaterial(new AibouMaterial
        {
            Name = "WaveShadowCutout",
            ShaderSurfaceContractId = WaveCutoutShader.Surface.ContractAssetId,
            ShaderSurfaceId = WaveCutoutShader.Surface.SurfaceId,
            AlphaCutoff = 0.5f,
            Vectors = { [MaterialParameterNames.BaseColor] = new Vector4(0.9f, 0.2f, 0.1f, 1f) }
        });
        var opaque = content.RegisterMaterial(new AibouMaterial
        {
            Name = "WaveShadowOpaque",
            ShaderSurfaceContractId = WaveCutoutShader.Surface.ContractAssetId,
            ShaderSurfaceId = WaveCutoutShader.Surface.SurfaceId,
            AlphaCutoff = 0f,
            Vectors = { [MaterialParameterNames.BaseColor] = new Vector4(0.9f, 0.2f, 0.1f, 1f) }
        });

        renderer.Scene.AddInstance(
            content.RegisterMesh(MaterialShaderE2ETests.CreateVerticalQuad(8f, 8f)),
            receiver,
            Matrix4x4.CreateTranslation(0f, 0f, -1f));
        (string Name, float Y, bool Skinned, bool Morphed, DeformationHandle Deformation)[] cases =
        [
            ("static", 1.8f, false, false, default),
            ("skinned", 0.6f, true, false, new DeformationHandle(1)),
            ("morphed", -0.6f, false, true, new DeformationHandle(2)),
            ("combined", -1.8f, true, true, new DeformationHandle(3))
        ];
        List<uint> casters = [];
        foreach (var testCase in cases)
        {
            var mesh = content.RegisterMesh(CreateMesh(
                skinned: testCase.Skinned,
                morphed: testCase.Morphed));
            casters.Add(renderer.Scene.AddInstance(
                mesh,
                cutout,
                Matrix4x4.CreateTranslation(0f, testCase.Y, 0f),
                deformation: testCase.Deformation));
        }

        host.RunFrames(4);
        byte[] cutoutShadow = MaterialShaderE2ETests.ReadBackbuffer(host, out uint width, out _);

        for (int i = 0; i < cases.Length; i++)
        {
            Assert.True(renderer.Scene.RemoveInstance(casters[i]));
            var mesh = content.RegisterMesh(CreateMesh(cases[i].Skinned, cases[i].Morphed));
            renderer.Scene.AddInstance(
                mesh,
                opaque,
                Matrix4x4.CreateTranslation(0f, cases[i].Y, 0f),
                deformation: cases[i].Deformation);
        }

        host.RunFrames(1, fixedDeltaTimeSeconds: 0.0);
        byte[] opaqueShadow = MaterialShaderE2ETests.ReadBackbuffer(host, out _, out _);

        foreach (var testCase in cases)
        {
            var rowCenter = MaterialShaderE2ETests.ProjectWorldToPixel(
                renderer.Scene.Camera, new Vector3(0f, testCase.Y, -1f), width, Size);
            int changedShadowPixels = 0;
            for (int y = rowCenter.Y - 8; y <= rowCenter.Y + 8; y++)
            {
                for (int x = 16; x < 112; x++)
                {
                    if (x is >= 45 and <= 83)
                    {
                        continue;
                    }

                    int offset = (y * (int)width + x) * 4;
                    if (Math.Abs(opaqueShadow[offset] - cutoutShadow[offset]) > 12)
                    {
                        changedShadowPixels++;
                    }
                }
            }

            Assert.True(changedShadowPixels > 12,
                $"{testCase.Name}: opaque and cutout casters should produce distinct live shadow silhouettes " +
                $"outside their camera-visible geometry; changed receiver pixels: {changedShadowPixels}.");
        }
    }

    private static float TemporalShift(double timeSeconds) =>
        0.18f * MathF.Sin((float)timeSeconds * 2f);

    private static float SpatialOffsetAtCenter(float texCoordX)
    {
        const float halfPhase = 0.55f;
        if (texCoordX <= 0.5f)
        {
            return 0.12f * (
                0.5f * MathF.Sin(-halfPhase)
                + texCoordX * MathF.Sin(halfPhase + 1f)
                + (0.5f - texCoordX) * MathF.Sin(halfPhase));
        }

        return 0.12f * (
            (1f - texCoordX) * MathF.Sin(-halfPhase)
            + (texCoordX - 0.5f) * MathF.Sin(1f - halfPhase)
            + 0.5f * MathF.Sin(halfPhase + 1f));
    }

    private static float SpatialOffsetOnRightAtY(float y)
    {
        const float halfHeight = 0.275f;
        float topWeight = (y + halfHeight) / (2f * halfHeight);
        float bottom = 0.12f * MathF.Sin(1f - 2f * halfHeight);
        float top = 0.12f * MathF.Sin(1f + 2f * halfHeight);
        return bottom + (top - bottom) * topWeight;
    }

    private static AibouMesh CreateTemporalMotionMesh()
    {
        AibouMesh source = MaterialShaderE2ETests.CreateVerticalQuad(0.9f, 0.55f);
        AibouVertex[] vertices = source.Vertices;
        for (int i = 0; i < vertices.Length; i++)
        {
            AibouVertex vertex = vertices[i];
            vertex.TexCoord.X = -2f * vertex.Position.Y;
            vertices[i] = vertex;
        }

        return new AibouMesh
        {
            Name = "WaveTemporalMotion",
            Vertices = vertices,
            Indices = source.Indices,
            Bounds = source.Bounds
        };
    }

    private static AibouMesh CreateMesh(bool skinned, bool morphed)
    {
        AibouMesh source = MaterialShaderE2ETests.CreateVerticalQuad(0.9f, 0.55f, skinned);
        if (!morphed)
        {
            return source;
        }

        Vector3[] deltas = new Vector3[source.Vertices.Length];
        Array.Fill(deltas, new Vector3(0.12f, 0f, 0f));
        return new AibouMesh
        {
            Name = $"Wave_{(skinned ? "Skinned" : "Static")}_Morph",
            Vertices = source.Vertices,
            Indices = source.Indices,
            Bounds = source.Bounds,
            MorphTargets = [new AibouMorphTarget { Name = "Shift", PositionDeltas = deltas }]
        };
    }
}
