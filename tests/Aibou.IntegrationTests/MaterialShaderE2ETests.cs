using System.Numerics;
using System.Text;
using Aibou.Core.Deformation;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Rendering;
using Aibou.Rendering.Lighting;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;
using Aibou.Rhi.D3D12;
using Aibou.Shaders;
using Aibou.UnitTests;
using PackagedSdkReplay.Library;
using Xunit;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
[Collection("AllocationGate")]
public sealed class MaterialShaderE2ETests
{
    internal const uint Size = 128;

    [Fact]
    public void StandardRenderer_WithoutSky_ToneMapsStudioBackgroundBeforeFxaa()
    {
        using IAibouHost host = CreateWarpHost(o =>
        {
            o.EnableFxaa = true;
            o.ClearColor = new Color4(.05383f, .07601f, .08518f);
        });
        host.Start();
        var scene = host.Services.GetRequiredService<RendererSubsystem>().Scene;
        scene.Exposure = 1;
        scene.VignetteStrength = 0;
        host.RunFrames(3);
        var pixel = Pixel(ReadBackbuffer(host, out uint width, out _), width, 64, 64);
        Assert.InRange((int)pixel.R, 62, 64);
        Assert.InRange((int)pixel.G, 81, 83);
        Assert.InRange((int)pixel.B, 88, 90);
    }

    [Fact]
    public void SurfaceEvaluator_InheritsLightingAndModifiesIndividualStandardProperties()
    {
        using IAibouHost host = CreateWarpHost();
        host.Start();
        var content = host.Services.GetRequiredService<ContentManager>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        renderer.Materials!.RegisterSurface(GlazeShader.Surface, GlazeShader.Module);
        var scene = renderer.Scene;
        scene.Camera = MakeCamera(new Vector3(0f, 0f, 3f), Vector3.Zero);
        scene.SunLight = new DirectionalLight
        {
            // Keep the directional probes below output saturation.
            Direction = -Vector3.UnitZ, Color = Vector3.One, Intensity = 0.5f, CastsShadows = true
        };
        scene.Sky.SkyIntensity = 0f;
        scene.Sky.IblIntensity = 0f;
        var quad = content.RegisterMesh(CreateVerticalQuad(2.4f, 2.4f));
        var stock = content.RegisterMaterial(new AibouMaterial
        {
            Name = "Stock",
            Scalars = { ["roughness"] = 0.85f },
            Vectors = { [MaterialParameterNames.BaseColor] = Vector4.One }
        });
        var glaze = content.RegisterMaterial(new AibouMaterial
        {
            Name = "Glaze",
            ShaderSurfaceContractId = GlazeShader.Surface.ContractAssetId,
            ShaderSurfaceId = GlazeShader.Surface.SurfaceId,
            Scalars = { ["roughness"] = 0.85f },
            Vectors = { [MaterialParameterNames.BaseColor] = Vector4.One }
        });

        byte[] Draw()
        {
            host.RunFrames(3);
            return ReadBackbuffer(host, out _, out _);
        }

        const int cpuPixelTolerance = 3;
        SurfaceValues cpuRedSurface = GlazeShader.Evaluate(new SurfaceValues
        {
            TexCoord = new Float2(0.25f, 0.25f),
            BaseColor = new Float3(1f, 1f, 1f),
            Normal = new Float3(0f, 0f, 1f),
            Roughness = 0.85f
        });
        SurfaceValues cpuBlueSurface = GlazeShader.Evaluate(new SurfaceValues
        {
            TexCoord = new Float2(0.75f, 0.25f),
            BaseColor = new Float3(1f, 1f, 1f),
            Normal = new Float3(0f, 0f, 1f),
            Roughness = 0.85f
        });

        AssetHandle<AibouMaterial> CpuColorMaterial(string name, Float3 color) =>
            content.RegisterMaterial(new AibouMaterial
            {
                Name = name,
                Scalars = { ["roughness"] = 0.85f },
                Vectors = { [MaterialParameterNames.BaseColor] = new Vector4(color.x, color.y, color.z, 1f) }
            });

        void AssertCpuPixelParity(
            string probe,
            (byte R, byte G, byte B, byte A) gpu,
            (byte R, byte G, byte B, byte A) cpuMaterial)
        {
            Assert.True(
                Math.Abs(gpu.R - cpuMaterial.R) <= cpuPixelTolerance &&
                Math.Abs(gpu.G - cpuMaterial.G) <= cpuPixelTolerance &&
                Math.Abs(gpu.B - cpuMaterial.B) <= cpuPixelTolerance,
                $"CPU/GPU {probe} mismatch (±{cpuPixelTolerance} RGB): surface={gpu}, " +
                $"CPU-evaluated standard material={cpuMaterial}.");
        }

        uint id = scene.AddInstance(quad, stock, Matrix4x4.Identity);
        byte[] baseline = Draw();
        scene.RemoveInstance(id);
        id = scene.AddInstance(quad, glaze, Matrix4x4.Identity);
        byte[] authored = Draw();
        var red = Pixel(authored, Size, 44, 44);
        var blue = Pixel(authored, Size, 84, 44);
        Assert.True(red.R > red.B + 40 && blue.B > blue.R + 40, $"Pigment: {red}, {blue}");
        scene.RemoveInstance(id);
        id = scene.AddInstance(quad, CpuColorMaterial("CpuRed", cpuRedSurface.BaseColor), Matrix4x4.Identity);
        byte[] cpuRedPixels = Draw();
        var cpuRedPixel = Pixel(cpuRedPixels, Size, 44, 44);
        AssertCpuPixelParity("red pigment at (44,44)", red, cpuRedPixel);
        scene.RemoveInstance(id);
        id = scene.AddInstance(quad, CpuColorMaterial("CpuBlue", cpuBlueSurface.BaseColor), Matrix4x4.Identity);
        byte[] cpuBluePixels = Draw();
        var cpuBluePixel = Pixel(cpuBluePixels, Size, 84, 44);
        AssertCpuPixelParity("blue pigment at (84,44)", blue, cpuBluePixel);
        scene.RemoveInstance(id);
        id = scene.AddInstance(quad, glaze, Matrix4x4.Identity);
        var tiltedBaseline = Pixel(baseline, Size, 44, 84);
        var tiltedAuthored = Pixel(authored, Size, 44, 84);
        Assert.True(Luma(tiltedAuthored) < Luma(tiltedBaseline) - 15,
            $"The tilted normal must face away from the key at (44,84): baseline={tiltedBaseline} " +
            $"luma={Luma(tiltedBaseline):F2}, authored={tiltedAuthored} luma={Luma(tiltedAuthored):F2}.");
        scene.RemoveInstance(id);
        scene.SunLight.Intensity = 0f;
        scene.PointLights[0] = PointLight.Create(new Vector3(0.55f, -0.55f, 1f), 6f, Vector3.One, 4f);
        scene.PointLightCount = 1;
        var metallicStock = content.RegisterMaterial(new AibouMaterial
        {
            Name = "MetalStock",
            Scalars = { ["metallic"] = 1f, ["roughness"] = 0.85f },
            Vectors = { [MaterialParameterNames.BaseColor] = new Vector4(0.8f, 0.8f, 0.8f, 1f) }
        });
        var metallicGlaze = content.RegisterMaterial(new AibouMaterial
        {
            Name = "MetalGlaze",
            ShaderSurfaceContractId = GlazeShader.Surface.ContractAssetId,
            ShaderSurfaceId = GlazeShader.Surface.SurfaceId,
            Scalars = { ["metallic"] = 1f, ["roughness"] = 0.85f },
            Vectors = { [MaterialParameterNames.BaseColor] = new Vector4(0.8f, 0.8f, 0.8f, 1f) }
        });
        id = scene.AddInstance(quad, metallicStock, Matrix4x4.Identity);
        byte[] roughHighlight = Draw();
        scene.RemoveInstance(id);
        id = scene.AddInstance(quad, metallicGlaze, Matrix4x4.Identity);
        byte[] polishedHighlight = Draw();
        float MeanLuma(byte[] rgba)
        {
            float total = 0f;
            for (int y = 78; y <= 82; y++)
            {
                for (int x = 78; x <= 82; x++)
                {
                    total += Luma(Pixel(rgba, Size, x, y));
                }
            }

            return total / 25f;
        }

        float roughHighlightLuma = MeanLuma(roughHighlight);
        float polishedHighlightLuma = MeanLuma(polishedHighlight);
        Assert.True(polishedHighlightLuma > roughHighlightLuma + 20f,
            $"The polished 5x5 highlight at (78..82,78..82) must exceed rough stock: " +
            $"stock luma={roughHighlightLuma:F2}, polished luma={polishedHighlightLuma:F2}.");

        scene.RemoveInstance(id);
        scene.PointLightCount = 0;
        scene.SunLight.Intensity = 0.5f;
        scene.SunLight.Direction = -Vector3.UnitZ;
        id = scene.AddInstance(quad, glaze, Matrix4x4.Identity);
        authored = Draw();

        scene.SunLight.Direction = Vector3.Normalize(new Vector3(-1f, 0f, -1f));
        byte[] relit = Draw();
        var tiltedRelit = Pixel(relit, Size, 44, 84);
        Assert.True(Luma(tiltedRelit) > Luma(tiltedAuthored) + 10,
            $"Changing the key direction must relight (44,84): authored={tiltedAuthored} " +
            $"luma={Luma(tiltedAuthored):F2}, relit={tiltedRelit} luma={Luma(tiltedRelit):F2}.");
        uint blocker = scene.AddInstance(quad, stock,
            Matrix4x4.CreateScale(0.22f) * Matrix4x4.CreateTranslation(0.25f, 0.55f, 0.8f));
        byte[] shadowed = Draw();
        scene.RemoveInstance(blocker);
        var unshadowedPixel = Pixel(relit, Size, 44, 44);
        var shadowedPixel = Pixel(shadowed, Size, 44, 44);
        Assert.True(Luma(shadowedPixel) < Luma(unshadowedPixel) - 5,
            $"The off-axis occluder must shadow the authored surface at (44,44): unshadowed={unshadowedPixel} " +
            $"luma={Luma(unshadowedPixel):F2}, shadowed={shadowedPixel} luma={Luma(shadowedPixel):F2}.");
    }

    private sealed class LastJointProvider : IDeformationProvider
    {
        private readonly Matrix4x4[] _bones;
        private readonly Matrix4x4[] _previous;
        private ulong _version = 1;

        public LastJointProvider(int count)
        {
            _bones = new Matrix4x4[count];
            _previous = new Matrix4x4[count];
            Array.Fill(_bones, Matrix4x4.Identity);
            Array.Fill(_previous, Matrix4x4.Identity);
            _bones[^1] = Matrix4x4.CreateTranslation(0.9f, 0f, 0f);
        }

        public void Move(float x)
        {
            Array.Copy(_bones, _previous, _bones.Length);
            _bones[^1] = Matrix4x4.CreateTranslation(x, 0f, 0f);
            _version++;
        }

        public bool TryGetDeformation(DeformationHandle handle, out DeformationFrameData data)
        {
            data = new DeformationFrameData(_bones, _previous, ReadOnlySpan<float>.Empty,
                ReadOnlySpan<float>.Empty, new BoundingSphere(Vector3.Zero, 3f), _version);
            return handle.IsValid;
        }
    }

    private sealed class SingleBoneProvider : IDeformationProvider
    {
        private readonly Matrix4x4[] _bones = [Matrix4x4.Identity];

        public bool TryGetDeformation(DeformationHandle handle, out DeformationFrameData data)
        {
            data = new DeformationFrameData(_bones, _bones, ReadOnlySpan<float>.Empty,
                ReadOnlySpan<float>.Empty, new BoundingSphere(Vector3.Zero, 1f), 1);
            return handle.IsValid;
        }
    }

    [Fact]
    public void DeferredGBufferMultiLightLightingMatchesForwardPbr()
    {
        static (byte R, byte G, byte B, byte A) Render(RenderStrategy strategy, float intensity)
        {
            using var host = CreateWarpHost(o =>
            {
                o.Strategy = strategy;
                o.EnableSky = true;
                o.EnableProbeGi = true;
                o.EnableClusteredLighting = true;
                o.EnableSsao = true;
                o.MaxShadowedSpotLights = 1;
                o.MaxShadowedAreaLights = 1;
            });
            host.Start();
            var content = host.Services.GetRequiredService<ContentManager>();
            var renderer = host.Services.GetRequiredService<RendererSubsystem>();
            renderer.Scene.Camera = MakeCamera(new Vector3(0f, 0f, 3f), Vector3.Zero);
            renderer.Scene.SunLight = new DirectionalLight
            {
                Direction = -Vector3.UnitZ, Color = Vector3.One, Intensity = intensity, CastsShadows = true
            };
            renderer.Scene.Sky.SkyIntensity = 0.2f;
            renderer.Scene.Sky.IblIntensity = 0.3f;
            renderer.Scene.PointLights[0] = PointLight.Create(
                new Vector3(-0.65f, -0.5f, 1.1f), 5f, new Vector3(1f, 0.7f, 0.5f), 1.2f);
            renderer.Scene.PointLightCount = 1;
            SpotLight spot = SpotLight.Create(
                new Vector3(0.65f, 0.4f, 1.2f), -Vector3.UnitZ, 5f, 0.25f, 0.5f,
                new Vector3(0.5f, 0.7f, 1f), 0.8f);
            spot.CastShadows = true;
            renderer.Scene.SpotLights[0] = spot;
            renderer.Scene.SpotLightCount = 1;
            AreaLight area = AreaLight.CreateRectangle(
                new Vector3(0f, 0.7f, 1.4f),
                Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI),
                1.2f, 0.8f, 5f, 4f, new Vector3(0.7f, 0.8f, 1f), sampleCount: 1);
            area.CastShadows = true;
            renderer.Scene.AreaLights[0] = area;
            renderer.Scene.AreaLightCount = 1;
            renderer.Scene.AddInstance(content.RegisterMesh(CreateVerticalQuad(2f, 2f)),
                content.RegisterMaterial(new AibouMaterial
                {
                    Name = "DeferredPbr",
                    Scalars = { ["roughness"] = 0.65f, ["metallic"] = 0.2f },
                    Vectors = { [MaterialParameterNames.BaseColor] = new Vector4(0.7f, 0.35f, 0.1f, 1f) }
                }), Matrix4x4.Identity);
            host.RunFrames(2);
            Assert.Equal(0, renderer.DrawsDroppedLastFrame);
            if (strategy == RenderStrategy.Deferred)
            {
                Assert.Contains(renderer.RenderGraphPasses, p => p.Name == "GBufferPass");
                Assert.Contains(renderer.RenderGraphPasses, p => p.Name == "DeferredLightingPass");
            }
            return Pixel(ReadBackbuffer(host, out uint width, out _), width, 64, 64);
        }

        var forward = Render(RenderStrategy.Forward, 1.5f);
        var deferred = Render(RenderStrategy.Deferred, 1.5f);
        var dark = Render(RenderStrategy.Deferred, 0f);
        Assert.True(deferred.R > dark.R + 10);
        Assert.InRange(Math.Abs(deferred.R - forward.R), 0, 2);
        Assert.InRange(Math.Abs(deferred.G - forward.G), 0, 2);
        Assert.InRange(Math.Abs(deferred.B - forward.B), 0, 2);
    }

    [Fact]
    public void SkinnedPaletteOverflow_DropsExcessDrawsWithoutCrashing()
    {
        using IAibouHost host = AibouHostBuilder.Create()
            .UseD3D12Rhi(o =>
            {
                o.InitialWidth = Size;
                o.InitialHeight = Size;
                o.AdapterPreference = RhiAdapterPreference.Software;
            })
            .AddContentSystem()
            .AddSingleton<IDeformationProvider>(new SingleBoneProvider())
            .AddStandard3DRenderer(o =>
            {
                o.Width = Size;
                o.Height = Size;
                o.ShadowMapSize = 128;
                o.MaxSceneInstances = 300;
                o.MaxDrawsPerFrame = 1024;
                o.MaxSkinnedPalettesPerFrame = 256;
                o.EnableSky = false;
                o.EnableSsao = false;
                o.EnableProbeGi = false;
                o.EnableTemporalJitter = false;
                o.EnableDepthPrePass = true;
            })
            .Build();
        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<ContentManager>();
        renderer.Scene.Camera = MakeCamera(new Vector3(0f, 0f, 3f), Vector3.Zero);
        renderer.Scene.SunLight.CastsShadows = false;
        var mesh = content.RegisterMesh(CreateVerticalQuad(0.1f, 0.1f, skinned: true));
        var material = content.RegisterMaterial(new AibouMaterial
        {
            Name = "PaletteOverflow",
            ShadingModel = MaterialShadingModel.Unlit
        });
        for (uint i = 1; i <= 260; i++)
        {
            renderer.Scene.AddInstance(mesh, material, Matrix4x4.CreateTranslation(0f, 0f, -(float)i * 0.001f),
                deformation: new DeformationHandle(i));
        }

        host.RunFrames(2);
        Assert.True(renderer.SkinnedDrawsDroppedLastFrame >= 4);
        Assert.Equal(renderer.SkinnedDrawsDroppedLastFrame, renderer.PaletteLimitDropsLastFrame);
        Assert.Equal(0, renderer.MatrixLimitDropsLastFrame);
        Assert.True(renderer.DrawsDroppedLastFrame >= renderer.SkinnedDrawsDroppedLastFrame);
    }

    [Fact]
    public void MultiPrimitiveCharacter_UsesOnePaletteAcrossAllPassesAndPoseChanges()
    {
        var provider = new LastJointProvider(200);
        provider.Move(0f);
        using IAibouHost host = AibouHostBuilder.Create()
            .UseD3D12Rhi(o =>
            {
                o.InitialWidth = Size;
                o.InitialHeight = Size;
                o.AdapterPreference = RhiAdapterPreference.Software;
            })
            .AddContentSystem()
            .AddSingleton<IDeformationProvider>(provider)
            .AddStandard3DRenderer(o =>
            {
                o.Width = Size;
                o.Height = Size;
                o.ShadowMapSize = 128;
                o.EnableSky = false;
                o.EnableSsao = false;
                o.EnableProbeGi = false;
                o.EnableTemporalJitter = false;
                o.EnableDepthPrePass = true;
                o.EnableHairShadow = true;
                o.EnableScreenSpaceOutlines = true;
            })
            .Build();
        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<ContentManager>();
        renderer.Scene.Camera = MakeCamera(new Vector3(0f, 0f, 3f), Vector3.Zero);
        var opaque = content.RegisterMaterial(new AibouMaterial
        { Name = "CharacterSkin", ShadingModel = MaterialShadingModel.Unlit, Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = new Vector4(0.95f, 0.1f, 0.05f, 1f) } });
        var hair = content.RegisterMaterial(new AibouMaterial
        { Name = "CharacterHair", ShadingModel = MaterialShadingModel.Unlit, Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = new Vector4(0.1f, 0.05f, 0.05f, 1f) } });
        var glass = content.RegisterMaterial(new AibouMaterial
        { Name = "CharacterTransparent", ShadingModel = MaterialShadingModel.Unlit, BlendMode = MaterialBlendMode.AlphaBlend, Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = new Vector4(0.1f, 0.2f, 0.9f, 0.5f) } });
        Assert.True(content.TryGetMaterial(opaque, out var skinAsset));
        Assert.True(content.TryGetMaterial(hair, out var hairAsset));
        renderer.Materials!.Resolve(opaque, skinAsset!).OutlineWidth = 0.02f;
        renderer.Materials.Resolve(hair, hairAsset!).CastsHairShadow = true;
        renderer.Materials.Resolve(hair, hairAsset!).ConfigureHairMask();
        var primitive = CreateVerticalQuad(0.16f, 0.7f, skinned: true);
        for (int vertex = 0; vertex < primitive.Vertices.Length; vertex++)
        {
            primitive.Vertices[vertex].BoneIndex0 = 199;
        }

        var mesh = content.RegisterMesh(primitive);
        for (int i = 0; i < 16; i++)
        {
            var material = i == 8 ? hair : i == 15 ? glass : opaque;
            renderer.Scene.AddInstance(mesh, material,
                Matrix4x4.CreateTranslation((i - 7.5f) * 0.11f, 0f, 0f),
                deformation: new DeformationHandle(1));
        }
        host.RunFrames(2);
        byte[] before = ReadBackbuffer(host, out uint width, out _);
        provider.Move(0.5f);
        host.RunFrames(2);
        byte[] after = ReadBackbuffer(host, out _, out _);
        Assert.Equal(0, renderer.DrawsDroppedLastFrame);
        Assert.Equal(1, renderer.UniqueSkinnedPalettesLastFrame);
        Assert.Contains(renderer.RenderGraphPasses, pass => pass.Name == "DepthPrePass");
        Assert.Contains(renderer.RenderGraphPasses, pass => pass.Name == "HairShadowPass");
        Assert.Contains(renderer.RenderGraphPasses, pass => pass.Name == "OutlinePass");
        Assert.Contains(renderer.RenderGraphPasses, pass => pass.Name == "TransparentForwardPass");
        // Only opaque casters participate; cascades cull independently and can batch adjacent instances.
        Assert.InRange(renderer.ShadowDrawsLastFrame, 1, 15 * 4);
        Assert.NotEqual(before, after);
        Assert.True(Pixel(after, width, 103, 64).R > Pixel(before, width, 103, 64).R);
        AllocationGate.AssertZeroTotalAllocations(() => host.RunFrames(1), warmupFrames: 5, measuredFrames: 10);
        AllocationGate.AssertZeroAllocation(() => host.RunFrames(1), warmupFrames: 15, measuredFrames: 30);
    }

    [Theory]
    [InlineData(200, false)]
    [InlineData(513, false)]
    [InlineData(513, true)]
    public void LargeBonePalette_UsesLastJointWithoutClamping(int count, bool cache)
    {
        using IAibouHost host = AibouHostBuilder.Create()
            .UseD3D12Rhi(o =>
            {
                o.InitialWidth = Size;
                o.InitialHeight = Size;
                o.AdapterPreference = RhiAdapterPreference.Software;
            })
            .AddContentSystem()
            .AddSingleton<IDeformationProvider>(new LastJointProvider(count))
            .AddStandard3DRenderer(o =>
            {
                o.EnableComputeSkinCache = cache;
                o.Width = Size;
                o.Height = Size;
                o.EnableSky = false;
                o.EnableSsao = false;
                o.EnableTemporalJitter = false;
                o.EnableProbeGi = false;
            })
            .Build();
        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<ContentManager>();
        renderer.Scene.Camera = MakeCamera(new Vector3(0f, 0f, 3f), Vector3.Zero);
        var mesh = CreateVerticalQuad(0.5f, 0.5f, skinned: true);
        for (int i = 0; i < mesh.Vertices.Length; i++)
        {
            mesh.Vertices[i].BoneIndex0 = (uint)(count - 1);
        }

        var red = content.RegisterMaterial(new AibouMaterial
        { Name = "LastJoint", ShadingModel = MaterialShadingModel.Unlit, Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = new Vector4(0.95f, 0.05f, 0.05f, 1f) } });
        renderer.Scene.AddInstance(content.RegisterMesh(mesh), red, Matrix4x4.Identity,
            deformation: new DeformationHandle(1));
        host.RunFrames(2);
        byte[] pixels = ReadBackbuffer(host, out uint width, out _);
        Assert.True(Pixel(pixels, width, 97, 64).R > Pixel(pixels, width, 64, 64).R + 25,
            "The final joint should shift the skinned quad toward the right side.");
    }

    private sealed class InMemoryContentProvider : IContentProvider
    {
        private readonly Dictionary<string, byte[]> _files = new(StringComparer.OrdinalIgnoreCase);

        public string Name => "InMemoryTest";

        public void AddText(string uri, string text) => _files[uri] = Encoding.UTF8.GetBytes(text);

        public bool CanHandle(string uri) => _files.ContainsKey(uri);

        public Task<Stream> OpenReadAsync(string uri, CancellationToken ct = default)
        {
            if (!_files.TryGetValue(uri, out byte[]? data))
            {
                throw new FileNotFoundException($"Missing in-memory asset '{uri}'.", uri);
            }
            return Task.FromResult<Stream>(new MemoryStream(data, writable: false));
        }
    }

    internal static IAibouHost CreateWarpHost(
        Action<RendererOptions>? configure = null,
        Action<ContentManager>? configureContent = null)
    {
        IAibouHost host = AibouHostBuilder.Create()
            .UseD3D12Rhi(o =>
            {
                o.InitialWidth = Size;
                o.InitialHeight = Size;
                o.AdapterPreference = RhiAdapterPreference.Software;
            })
            .AddContentSystem()
            .AddStandard3DRenderer(o =>
            {
                o.Width = Size;
                o.Height = Size;
                o.EnableTemporalJitter = false;
                o.EnableSky = false;
                o.EnableSsao = false;
                o.EnableProbeGi = false;
                configure?.Invoke(o);
            })
            .Build();

        if (configureContent is not null)
        {
            configureContent(host.Services.GetRequiredService<ContentManager>());
        }

        return host;
    }

    internal static byte[] ReadBackbuffer(IAibouHost host, out uint w, out uint h)
    {
        var rhi = host.Services.GetRequiredService<IRhiDevice>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        byte[] rgba = new byte[renderer.Options.Width * renderer.Options.Height * 4];
        Assert.True(rhi.TryReadbackTexture2D(rhi.GetBackBufferTexture(), rgba, out w, out h));
        return rgba;
    }

    internal static (byte R, byte G, byte B, byte A) Pixel(byte[] rgba, uint w, int x, int y)
    {
        int idx = (y * (int)w + x) * 4;
        return (rgba[idx], rgba[idx + 1], rgba[idx + 2], rgba[idx + 3]);
    }

    internal static float Luma((byte R, byte G, byte B, byte A) p) =>
        0.2126f * p.R + 0.7152f * p.G + 0.7152f * 0f + 0.0722f * p.B;

    internal static CameraState MakeCamera(Vector3 position, Vector3 target)
    {
        var cam = new CameraState
        {
            Position = position,
            Target = target,
            Up = Vector3.UnitY,
            FovYRadians = MathF.PI / 3f,
            NearPlane = 0.1f,
            FarPlane = 100f,
            ViewportWidth = Size,
            ViewportHeight = Size
        };
        cam.UpdateMatrices(0, enableJitter: false);
        return cam;
    }

    internal static (int X, int Y) ProjectWorldToPixel(in CameraState cam, Vector3 worldPos, uint w, uint h)
    {
        Vector4 clip = Vector4.Transform(new Vector4(worldPos, 1f), cam.ViewProjectionMatrix);
        float ndcX = clip.X / clip.W;
        float ndcY = clip.Y / clip.W;
        int px = (int)MathF.Round((ndcX * 0.5f + 0.5f) * (w - 1));
        int py = (int)MathF.Round((0.5f - ndcY * 0.5f) * (h - 1));
        return (Math.Clamp(px, 0, (int)w - 1), Math.Clamp(py, 0, (int)h - 1));
    }

    internal static AibouMesh CreateVerticalQuad(float width, float height, bool skinned = false)
    {
        float hx = width * 0.5f;
        float hy = height * 0.5f;
        var verts = new AibouVertex[]
        {
            new() { Position = new(-hx, -hy, 0f), Normal = Vector3.UnitZ, TexCoord = new(0f, 1f), Tangent = new(1f, 0f, 0f, 1f), BoneWeights = skinned ? new(1f, 0f, 0f, 0f) : default },
            new() { Position = new( hx, -hy, 0f), Normal = Vector3.UnitZ, TexCoord = new(1f, 1f), Tangent = new(1f, 0f, 0f, 1f), BoneWeights = skinned ? new(1f, 0f, 0f, 0f) : default },
            new() { Position = new( hx,  hy, 0f), Normal = Vector3.UnitZ, TexCoord = new(1f, 0f), Tangent = new(1f, 0f, 0f, 1f), BoneWeights = skinned ? new(1f, 0f, 0f, 0f) : default },
            new() { Position = new(-hx,  hy, 0f), Normal = Vector3.UnitZ, TexCoord = new(0f, 0f), Tangent = new(1f, 0f, 0f, 1f), BoneWeights = skinned ? new(1f, 0f, 0f, 0f) : default }
        };
        uint[] indices = [0, 1, 2, 0, 2, 3];
        return new AibouMesh
        {
            Name = skinned ? "SkinnedQuad" : "StaticQuad",
            Vertices = verts,
            Indices = indices,
            Bounds = new Aibou.Core.Math.BoundingBox(new(-hx, -hy, -0.05f), new(hx, hy, 0.05f))
        };
    }

    [Theory]
    [InlineData(2f)]
    [InlineData(4f)]
    public void HairShadowMask_CastsVisibleShadowBeyondHairSilhouette(float cameraDistance)
    {
        using IAibouHost host = CreateWarpHost(o => o.EnableHairShadow = true);
        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<ContentManager>();
        renderer.Scene.Camera = MakeCamera(new Vector3(0f, 0f, cameraDistance), Vector3.Zero);
        renderer.Scene.SunLight.Direction = Vector3.Normalize(new Vector3(-0.8f, 0f, -1f));
        renderer.Scene.SunLight.Intensity = 3f;
        var face = content.RegisterMaterial(new AibouMaterial
        { Name = "FaceReceiver", ShadingModel = MaterialShadingModel.MToon, Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = new Vector4(1f, 0.9f, 0.8f, 1f), [MaterialParameterNames.ShadeColor] = new Vector4(0.08f, 0.04f, 0.03f, 1f) } });
        var hair = content.RegisterMaterial(new AibouMaterial
        { Name = "HairCaster", ShadingModel = MaterialShadingModel.Unlit, Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = new Vector4(0.1f, 0.1f, 0.1f, 1f) } });
        Assert.True(content.TryGetMaterial(face, out AibouMaterial? faceAsset));
        Assert.True(content.TryGetMaterial(hair, out AibouMaterial? hairAsset));
        var faceInstance = renderer.Materials!.Resolve(face, faceAsset!);
        faceInstance.ReceivesHairShadow = true;
        faceInstance.HairShadowOffset = 0.7f;
        faceInstance.MaxHairShadowDistance = 0.4f;
        faceInstance.HairShadowStrength = 1f;
        renderer.Materials.Resolve(hair, hairAsset!).CastsHairShadow = true;
        renderer.Scene.AddInstance(content.RegisterMesh(CreateVerticalQuad(2f, 2f)), face, Matrix4x4.Identity);
        var hairMesh = content.RegisterMesh(CreateVerticalQuad(0.35f, 0.7f));
        uint hairHandle = renderer.Scene.AddInstance(hairMesh,
            hair, Matrix4x4.CreateTranslation(0f, 0f, 0.3f));
        host.RunFrames(2);
        byte[] shadowed = ReadBackbuffer(host, out uint width, out uint height);
        Assert.Contains(renderer.RenderGraphPasses, pass => pass.Name == "HairShadowPass");
        AllocationGate.AssertZeroTotalAllocations(() => host.RunFrames(1), warmupFrames: 5, measuredFrames: 10);

        faceInstance.ReceivesHairShadow = false;
        host.RunFrames(2);
        byte[] unshadowed = ReadBackbuffer(host, out _, out _);
        int changedPixels = 0;
        for (int y = 16; y < (int)height - 16; y++)
        {
            for (int x = 16; x < (int)width - 16; x++)
            {
                if (x >= 54 && x <= 74)
                {
                    continue;
                }

                if (Math.Abs(shadowed[(y * (int)width + x) * 4] - unshadowed[(y * (int)width + x) * 4]) > 12)
                {
                    changedPixels++;
                }
            }
        }

        Assert.True(changedPixels > 20, $"Expected visible hair shadow on the face; changed pixels: {changedPixels}.");

        renderer.Scene.RemoveInstance(hairHandle);
        renderer.Scene.AddInstance(hairMesh, hair, Matrix4x4.CreateTranslation(0f, 0f, 1f));
        faceInstance.ReceivesHairShadow = true;
        host.RunFrames(2);
        byte[] distantEnabled = ReadBackbuffer(host, out _, out _);
        faceInstance.ReceivesHairShadow = false;
        host.RunFrames(2);
        byte[] distantDisabled = ReadBackbuffer(host, out _, out _);
        Assert.Equal(distantDisabled, distantEnabled);
    }

    [Fact]
    public void StencilHairMask_EyesRenderThroughHairOnlyAtMaskPixels()
    {
        using IAibouHost host = CreateWarpHost();
        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<ContentManager>();
        renderer.Scene.Camera = MakeCamera(new Vector3(0f, 0f, 3f), Vector3.Zero);
        var hair = content.RegisterMaterial(new AibouMaterial
        { Name = "MaskedHair", ShadingModel = MaterialShadingModel.Unlit, Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = new Vector4(0.9f, 0.1f, 0.1f, 1f) } });
        var eyes = content.RegisterMaterial(new AibouMaterial
        { Name = "ThroughHairEyes", ShadingModel = MaterialShadingModel.Unlit, Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = new Vector4(0.1f, 0.1f, 0.9f, 1f) } });
        Assert.True(content.TryGetMaterial(hair, out AibouMaterial? hairAsset));
        Assert.True(content.TryGetMaterial(eyes, out AibouMaterial? eyesAsset));
        renderer.Materials!.Resolve(hair, hairAsset!).ConfigureHairMask();
        renderer.Materials.Resolve(eyes, eyesAsset!).ConfigureEyesThroughHair(0x80, 0.5f);
        renderer.Scene.AddInstance(content.RegisterMesh(CreateVerticalQuad(0.7f, 0.7f)),
            hair, Matrix4x4.CreateTranslation(0f, 0f, 0.3f));
        host.RunFrames(2);
        byte[] hairOnly = ReadBackbuffer(host, out uint width, out _);
        renderer.Scene.AddInstance(content.RegisterMesh(CreateVerticalQuad(1.8f, 1.8f)),
            eyes, Matrix4x4.Identity);
        host.RunFrames(2);
        byte[] withEyes = ReadBackbuffer(host, out _, out _);
        var maskedBefore = Pixel(hairOnly, width, 64, 64);
        var maskedAfter = Pixel(withEyes, width, 64, 64);
        Assert.True(maskedAfter.B > maskedBefore.B + 15,
            $"Expected blue eyes through red hair, before {maskedBefore}, after {maskedAfter}.");
        Assert.Equal(Pixel(hairOnly, width, 95, 64), Pixel(withEyes, width, 95, 64));
    }

    [Fact]
    public void DepthPrePass_OccludesFarEyeBehindFaceButNotNearEyeBehindHair()
    {
        using IAibouHost host = CreateWarpHost(o => o.EnableDepthPrePass = true);
        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<ContentManager>();
        renderer.Scene.Camera = MakeCamera(new Vector3(0f, 0f, 3f), Vector3.Zero);
        var hair = content.RegisterMaterial(new AibouMaterial
        { Name = "DepthHair", ShadingModel = MaterialShadingModel.Unlit, Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = new Vector4(0.9f, 0.1f, 0.1f, 1f) } });
        var face = content.RegisterMaterial(new AibouMaterial
        { Name = "DepthFace", ShadingModel = MaterialShadingModel.Unlit, Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = new Vector4(0.9f, 0.8f, 0.6f, 1f) } });
        var eyes = content.RegisterMaterial(new AibouMaterial
        { Name = "DepthEyes", ShadingModel = MaterialShadingModel.Unlit, Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = new Vector4(0.05f, 0.1f, 0.95f, 1f) } });
        Assert.True(content.TryGetMaterial(hair, out var hairAsset));
        Assert.True(content.TryGetMaterial(eyes, out var eyeAsset));
        renderer.Materials!.Resolve(hair, hairAsset!).ConfigureHairMask();
        renderer.Materials.Resolve(eyes, eyeAsset!).ConfigureEyesThroughHair();
        renderer.Scene.AddInstance(content.RegisterMesh(CreateVerticalQuad(0.36f, 0.5f)),
            face, Matrix4x4.CreateTranslation(-0.2f, 0f, 0.12f));
        renderer.Scene.AddInstance(content.RegisterMesh(CreateVerticalQuad(0.85f, 0.7f)),
            hair, Matrix4x4.CreateTranslation(0f, 0f, 0.3f));
        host.RunFrames(2);
        byte[] before = ReadBackbuffer(host, out uint width, out _);
        renderer.Scene.AddInstance(content.RegisterMesh(CreateVerticalQuad(0.85f, 0.7f)),
            eyes, Matrix4x4.Identity);
        host.RunFrames(2);
        byte[] after = ReadBackbuffer(host, out _, out _);
        Assert.Equal(Pixel(before, width, 57, 64), Pixel(after, width, 57, 64));
        Assert.True(Pixel(after, width, 70, 64).B > Pixel(before, width, 70, 64).B + 15);
    }

    [Fact]
    public void DepthPrePass_CrispRimHairIsDarkInsideAndBrightAtSilhouette_WhileEyesStayOccluded()
    {
        using IAibouHost host = CreateWarpHost(o => o.EnableDepthPrePass = true);
        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<ContentManager>();
        renderer.Scene.Camera = MakeCamera(new Vector3(0f, 0f, 3f), Vector3.Zero);
        renderer.Scene.SunLight.Intensity = 4f;
        var face = content.RegisterMaterial(new AibouMaterial
        { Name = "RimFace", ShadingModel = MaterialShadingModel.Unlit, Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = new Vector4(0.35f, 0.3f, 0.3f, 1f) } });
        var hair = content.RegisterMaterial(new AibouMaterial
        { Name = "RimHair", ShadingModel = MaterialShadingModel.MToon, Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = new Vector4(0.04f, 0.04f, 0.04f, 1f), [MaterialParameterNames.RimColor] = new Vector4(1f, 1f, 1f, 0f) } });
        var eyes = content.RegisterMaterial(new AibouMaterial
        { Name = "RimEyes", ShadingModel = MaterialShadingModel.Unlit, Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = new Vector4(0.05f, 0.05f, 1f, 1f) } });
        Assert.True(content.TryGetMaterial(hair, out var hairAsset));
        Assert.True(content.TryGetMaterial(eyes, out var eyeAsset));
        var hairInstance = renderer.Materials!.Resolve(hair, hairAsset!);
        hairInstance.ConfigureHairMask();
        hairInstance.DepthRimWidth = 0.15f;
        renderer.Materials.Resolve(eyes, eyeAsset!).ConfigureEyesThroughHair();
        var tiltedHair = CreateVerticalQuad(0.85f, 0.7f);
        for (int i = 0; i < tiltedHair.Vertices.Length; i++)
        {
            tiltedHair.Vertices[i].Normal = Vector3.Normalize(new Vector3(1f, 0f, 1f));
        }

        renderer.Scene.AddInstance(content.RegisterMesh(CreateVerticalQuad(2f, 2f)), face, Matrix4x4.Identity);
        renderer.Scene.AddInstance(content.RegisterMesh(tiltedHair), hair, Matrix4x4.CreateTranslation(0f, 0f, 0.3f));
        hairInstance.CrispRim = false;
        host.RunFrames(2);
        byte[] withoutRim = ReadBackbuffer(host, out uint width, out _);
        hairInstance.CrispRim = true;
        host.RunFrames(2);
        byte[] withRim = ReadBackbuffer(host, out _, out _);
        Assert.True(Pixel(withRim, width, 64, 64).R <= Pixel(withoutRim, width, 64, 64).R + 3,
            "The hair interior must not receive the crisp rim contribution.");
        int brightEdgePixels = 0;
        for (int x = 75; x < 86; x++)
        {
            if (Pixel(withRim, width, x, 64).R > Pixel(withoutRim, width, x, 64).R + 8)
            {
                brightEdgePixels++;
            }
        }

        Assert.True(brightEdgePixels > 0, "Crisp rim should brighten hair at its silhouette, not its interior.");
        renderer.Scene.AddInstance(content.RegisterMesh(CreateVerticalQuad(0.85f, 0.7f)),
            eyes, Matrix4x4.CreateTranslation(0f, 0f, -0.05f));
        host.RunFrames(2);
        byte[] withFarEyes = ReadBackbuffer(host, out _, out _);
        Assert.Equal(Pixel(withRim, width, 64, 64), Pixel(withFarEyes, width, 64, 64));
    }

    [Fact]
    public void RearView_EyesThroughHairAreDiscardedButFrontViewIsVisible()
    {
        using IAibouHost host = CreateWarpHost();
        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<ContentManager>();
        var hair = content.RegisterMaterial(new AibouMaterial
        { Name = "RearHair", ShadingModel = MaterialShadingModel.Unlit, DoubleSided = true, Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = new Vector4(0.9f, 0.1f, 0.1f, 1f) } });
        var eyes = content.RegisterMaterial(new AibouMaterial
        { Name = "RearEyes", ShadingModel = MaterialShadingModel.Unlit, DoubleSided = true, Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = new Vector4(0.1f, 0.1f, 0.9f, 1f) } });
        Assert.True(content.TryGetMaterial(hair, out AibouMaterial? hairAsset));
        Assert.True(content.TryGetMaterial(eyes, out AibouMaterial? eyesAsset));
        renderer.Materials!.Resolve(hair, hairAsset!).ConfigureHairMask();
        var overlay = renderer.Materials.Resolve(eyes, eyesAsset!);
        overlay.ConfigureEyesThroughHair();
        renderer.Scene.AddInstance(content.RegisterMesh(CreateVerticalQuad(0.7f, 0.7f)),
            hair, Matrix4x4.CreateTranslation(0f, 0f, 0.3f));
        renderer.Scene.AddInstance(content.RegisterMesh(CreateVerticalQuad(1.8f, 1.8f)),
            eyes, Matrix4x4.Identity);
        renderer.Scene.Camera = MakeCamera(new Vector3(0f, 0f, 3f), Vector3.Zero);
        host.RunFrames(2);
        byte[] front = ReadBackbuffer(host, out uint width, out _);
        renderer.Scene.Camera = MakeCamera(new Vector3(0f, 0f, -3f), Vector3.Zero);
        host.RunFrames(2);
        byte[] rear = ReadBackbuffer(host, out _, out _);
        Assert.True(Pixel(front, width, 64, 64).B > Pixel(rear, width, 64, 64).B + 15);
        Assert.Equal(1f, overlay.Params.BaseColor.W);
    }

    [Fact]
    public void PerVertexFog_InterpolatesCornerDepthRatherThanComputingPerPixel()
    {
        using IAibouHost host = CreateWarpHost();
        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<ContentManager>();
        renderer.Scene.Camera = MakeCamera(new Vector3(0f, 0f, 3f), Vector3.Zero);
        renderer.Scene.FogColor = new Vector3(0.05f, 0.1f, 0.9f);
        renderer.Scene.FogStart = 3.05f;
        renderer.Scene.FogEnd = 3.2f;
        var red = content.RegisterMaterial(new AibouMaterial
        { Name = "FogVertexProbe", ShadingModel = MaterialShadingModel.Unlit, Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = new Vector4(0.9f, 0.1f, 0.1f, 1f) } });
        renderer.Scene.AddInstance(content.RegisterMesh(CreateVerticalQuad(1.8f, 1.8f)), red, Matrix4x4.Identity);
        host.RunFrames(2);
        byte[] fogged = ReadBackbuffer(host, out uint width, out _);
        renderer.Scene.FogEnd = 0f;
        host.RunFrames(2);
        byte[] clear = ReadBackbuffer(host, out _, out _);
        var f = Pixel(fogged, width, 64, 64);
        var c = Pixel(clear, width, 64, 64);
        Assert.True(f.B > c.B + 30 && f.R < c.R - 30, $"Fogged {f}, clear {c}.");
    }

    [Fact]
    public void ThreeDfxDacFilter_PreservesHardRgb565Edges()
    {
        using IAibouHost host = CreateWarpHost(o => o.EnableRetroPost = true);
        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<ContentManager>();
        renderer.Scene.Camera = MakeCamera(new Vector3(0f, 0f, 3f), Vector3.Zero);
        renderer.Scene.RetroPostMode = 1u;
        renderer.Scene.RetroDitherLevels = 31f;
        renderer.Scene.RetroFeedbackStrength = 0f;
        var bright = content.RegisterMaterial(new AibouMaterial
        { Name = "DacFilterEdge", ShadingModel = MaterialShadingModel.Unlit, Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = Vector4.One } });
        renderer.Scene.AddInstance(content.RegisterMesh(CreateVerticalQuad(1.2f, 1.8f)), bright,
            Matrix4x4.CreateTranslation(-0.6f, 0f, 0f));
        host.RunFrames(2);
        byte[] raw = ReadBackbuffer(host, out uint width, out _);
        renderer.Scene.Retro3dfx22BitFilter = true;
        host.RunFrames(2);
        byte[] filtered = ReadBackbuffer(host, out _, out _);
        int changed = 0;
        for (int x = 56; x <= 70; x++)
        {
            if (Math.Abs(Pixel(raw, width, x, 64).R - Pixel(filtered, width, x, 64).R) > 5)
            {
                changed++;
            }
        }

        Assert.Equal(0, changed);
    }

    [Fact]
    public void D3D12PipelineTable_ReusesSlots_After300Reloads()
    {
        using IAibouHost host = CreateWarpHost();
        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();

        host.RunFrames(2);
        for (int i = 0; i < 300; i++)
        {
            renderer.ReloadShaders();
            if ((i & 7) == 7)
            {
                host.RunFrames(3);
            }
        }

        host.RunFrames(4);
        var rhi = host.Services.GetRequiredService<IRhiDevice>();
        Assert.Equal(0, rhi.PendingDeferredReleases);
    }

    [Fact]
    public void HlslDxc_AllBuiltInTemplatesAndPasses_CompileCleanly()
    {
        using var device = new D3D12RhiDevice(new D3D12RhiOptions
        {
            InitialWidth = 64,
            InitialHeight = 64,
            AdapterPreference = RhiAdapterPreference.Software
        });
        var compiler = new DxcShaderCompiler();
        var lib = new ShaderLibrary(device, compiler, graphEmitter: new HlslGraphEmitter());

        string[] templates =
        [
            ShaderLibrary.StandardTemplateName,
            ShaderLibrary.MToonTemplateName,
            ShaderLibrary.UnlitTemplateName
        ];
        ShaderPassId[] passes =
        [
            ShaderPassId.ForwardMain,
            ShaderPassId.Transparent,
            ShaderPassId.ShadowCaster,
            ShaderPassId.RsmCaster,
            ShaderPassId.Outline
        ];

        foreach (string name in templates)
        {
            ShaderAsset asset = lib.FindByName(name)!;
            foreach (ShaderPassId pass in passes)
            {
                var perm = ShaderPermutationKey.Normalize(
                    ShaderFeatureFlags.AlphaTest | ShaderFeatureFlags.Emissive,
                    asset.DefaultShadingModel,
                    asset.SupportedFeatures,
                    pass);
                var vsKey = new ShaderVariantKey(asset.Id, pass, ShaderStage.Vertex, perm);
                byte[] vs = lib.VariantCache.GetOrCompile(in vsKey);
                Assert.NotEmpty(vs);

                var psKey = new ShaderVariantKey(asset.Id, pass, ShaderStage.Pixel, perm);
                byte[] ps = lib.VariantCache.GetOrCompile(in psKey);
                Assert.NotEmpty(ps);
            }
        }

    }

    [Fact]
    public void OptInHullAndEdgeOutlines_RunOnlyWhenEnabled()
    {
        using IAibouHost host = CreateWarpHost();
        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<ContentManager>();
        var mesh = content.RegisterMesh(CreateVerticalQuad(1.5f, 1.5f));
        var material = content.RegisterMaterial(new AibouMaterial
        {
            Name = "OptInOutline",
            ShadingModel = MaterialShadingModel.MToon
        });
        renderer.Scene.Camera = MakeCamera(new Vector3(0f, 0f, 3f), Vector3.Zero);
        renderer.Scene.AddInstance(mesh, material, Matrix4x4.Identity);
        host.RunFrames(2);
        int baseline = renderer.DrawCallsLastFrame;

        Assert.True(renderer.Materials!.TryGetInstance(material, out MaterialInstance? instance));
        instance!.OutlineWidth = 0.02f;
        renderer.Scene.ScreenSpaceOutlineStrength = 1.0f;
        host.RunFrames(2);
        Assert.Equal(baseline + 2, renderer.DrawCallsLastFrame);
        byte[] image = ReadBackbuffer(host, out uint width, out uint height);
        Assert.Equal(width * height * 4, (uint)image.Length);
    }

    // E2E 1: Custom surface material (Surfaces/Checker.surface.hlsl)
    [Fact]
    public void CustomSurfaceMaterial_Checker_RendersExpectedPixels()
    {
        using IAibouHost host = CreateWarpHost();
        host.Start();
        var content = host.Services.GetRequiredService<ContentManager>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();

        renderer.ShaderLibrary!.InMemorySources.SetSource("Hlsl/Surfaces/Checker.surface.hlsl", """
            SurfaceOutput EvaluateSurface(SurfaceInput i)
            {
                SurfaceOutput s = DefaultSurfaceOutput(i);
                float2 cell = floor(i.TexCoord * 2.0);
                float parity = fmod(cell.x + cell.y, 2.0);
                float3 col = parity < 0.5 ? float3(1.0, 0.0, 0.0) : float3(0.0, 0.0, 1.0);
                s.BaseColor = col;
                s.Emissive = col;
                return s;
            }
            """);

        ShaderAsset checkerAsset = renderer.ShaderLibrary.RegisterSurfaceShader("Custom/Checker", "Surfaces/Checker", ShadingModelId.Unlit);
        renderer.Materials!.RegisterTemplate(new MaterialTemplate("Custom/Checker", checkerAsset, ShadingModelId.Unlit));

        var quadMesh = content.RegisterMesh(CreateVerticalQuad(2.4f, 2.4f));
        var checkerMat = content.RegisterMaterial(new AibouMaterial
        {
            Name = "CheckerMat",
            ShaderTemplate = "Custom/Checker",
            ShadingModel = MaterialShadingModel.Unlit
        });

        renderer.Scene.Camera = MakeCamera(new Vector3(0f, 0f, 3.0f), Vector3.Zero);
        renderer.Scene.AddInstance(quadMesh, checkerMat, Matrix4x4.Identity);

        host.RunFrames(2);
        byte[] rgba = ReadBackbuffer(host, out uint w, out uint h);

        // Top-left cell: UV ~ (0.25, 0.25) -> cell (0,0) -> parity 0 -> red
        var pTopLeft = ProjectWorldToPixel(renderer.Scene.Camera, new Vector3(-0.6f, 0.6f, 0f), w, h);
        // Top-right cell: UV ~ (0.75, 0.25) -> cell (1,0) -> parity 1 -> blue
        var pTopRight = ProjectWorldToPixel(renderer.Scene.Camera, new Vector3(0.6f, 0.6f, 0f), w, h);

        var cRed = Pixel(rgba, w, pTopLeft.X, pTopLeft.Y);
        var cBlue = Pixel(rgba, w, pTopRight.X, pTopRight.Y);

        Assert.True(cRed.R > cRed.B + 80, $"Expected red checker cell at ({pTopLeft.X},{pTopLeft.Y}), got RGB=({cRed.R},{cRed.G},{cRed.B})");
        Assert.True(cBlue.B > cBlue.R + 80, $"Expected blue checker cell at ({pTopRight.X},{pTopRight.Y}), got RGB=({cBlue.R},{cBlue.G},{cBlue.B})");
    }

    // E2E 2: Load .aiboumat.json via IContentProvider, render, SetColor live update, 0 PSO misses
    [Fact]
    public async Task LoadMaterialJson_RenderAndLiveUpdateColor_ZeroPsoMisses()
    {
        var provider = new InMemoryContentProvider();
        provider.AddText("mem://red.aiboumat.json", """
        {
          "version": 1,
          "name": "JsonUnlit",
          "template": "Aibou/Unlit",
          "blend": "Opaque",
          "cull": "None",
          "params": {
            "baseColor": [1.0, 0.0, 0.0, 1.0]
          }
        }
        """);

        using IAibouHost host = CreateWarpHost(configureContent: cm => cm.RegisterProvider(provider));
        host.Start();
        var content = host.Services.GetRequiredService<ContentManager>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();

        AssetHandle<AibouMaterial> matHandle = await content.LoadMaterialAsync("mem://red.aiboumat.json");
        var quadMesh = content.RegisterMesh(CreateVerticalQuad(2.2f, 2.2f));

        renderer.Scene.Camera = MakeCamera(new Vector3(0f, 0f, 3.0f), Vector3.Zero);
        renderer.Scene.AddInstance(quadMesh, matHandle, Matrix4x4.Identity);

        host.RunFrames(2);
        byte[] rgba1 = ReadBackbuffer(host, out uint w, out uint h);
        var p1 = Pixel(rgba1, w, (int)w / 2, (int)h / 2);
        Assert.True(p1.R > p1.G + 80 && p1.R > p1.B + 80, $"Expected red pixel from JSON material, got RGB=({p1.R},{p1.G},{p1.B})");

        int missesBefore = renderer.ShaderLibrary!.Pipelines.MissCount;

        Assert.True(content.TryGetMaterial(matHandle, out AibouMaterial? asset));
        MaterialInstance inst = renderer.Materials!.Resolve(matHandle, asset!);
        Assert.True(inst.Template.TryGetParameterId("baseColor", out MaterialParamId baseColorId));
        Assert.True(baseColorId.IsValid);
        inst.SetColor(baseColorId, new Vector4(0f, 1f, 0f, 1f));

        host.RunFrames(2);
        byte[] rgba2 = ReadBackbuffer(host, out w, out h);
        var p2 = Pixel(rgba2, w, (int)w / 2, (int)h / 2);
        Assert.True(p2.G > p2.R + 80 && p2.G > p2.B + 80, $"Expected green pixel after SetColor, got RGB=({p2.R},{p2.G},{p2.B})");
        Assert.Equal(missesBefore, renderer.ShaderLibrary.Pipelines.MissCount);
    }

    // E2E 3: Opaque, alpha-cutout, emissive and unlit quads side by side
    [Fact]
    public void OpaqueCutoutEmissiveUnlit_SideBySide_RendersExpectedPixels()
    {
        using IAibouHost host = CreateWarpHost();
        host.Start();
        var content = host.Services.GetRequiredService<ContentManager>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();

        renderer.Scene.SunLight = new DirectionalLight
        {
            Direction = Vector3.Normalize(new Vector3(0f, -0.2f, -1f)),
            Color = Vector3.One,
            Intensity = 2.0f,
            CastsShadows = false
        };
        renderer.Scene.Sky.SkyIntensity = 0f;
        renderer.Scene.Sky.IblIntensity = 0f;
        renderer.Scene.Camera = MakeCamera(new Vector3(0f, 0f, 4.5f), Vector3.Zero);

        var quad = content.RegisterMesh(CreateVerticalQuad(0.8f, 0.8f));

        // 4x4 cutout texture: left half (x<2) alpha=0, right half (x>=2) alpha=255
        byte[] cutoutTexBytes = new byte[4 * 4 * 4];
        for (int y = 0; y < 4; y++)
        {
            for (int x = 0; x < 4; x++)
            {
                int i = (y * 4 + x) * 4;
                cutoutTexBytes[i + 0] = 255;
                cutoutTexBytes[i + 1] = 255;
                cutoutTexBytes[i + 2] = 255;
                cutoutTexBytes[i + 3] = x < 2 ? (byte)0 : (byte)255;
            }
        }
        var cutoutTexHandle = content.RegisterTexture(new AibouTexture { Width = 4, Height = 4, RgbaPixels = cutoutTexBytes });

        var opaqueMat = content.RegisterMaterial(new AibouMaterial
        { Name = "Opaque", Scalars = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.Roughness] = 0.8f }, Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = new Vector4(0.5f, 0.5f, 0.5f, 1f) } });
        var cutoutMat = content.RegisterMaterial(new AibouMaterial
        { Name = "Cutout", BlendMode = MaterialBlendMode.Opaque, AlphaCutoff = 0.5f, Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = new Vector4(0.9f, 0.9f, 0.1f, 1f) }, Textures = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = cutoutTexHandle } });
        var emissiveMat = content.RegisterMaterial(new AibouMaterial
        { Name = "Emissive", Scalars = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.EmissiveStrength] = 1.0f, [MaterialParameterNames.Roughness] = 0.8f }, Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = new Vector4(0.5f, 0.5f, 0.5f, 1f), [MaterialParameterNames.Emissive] = new Vector4(1.5f, 1.5f, 1.5f, 0f) } });
        var unlitMat = content.RegisterMaterial(new AibouMaterial
        { Name = "Unlit", ShaderTemplate = ShaderLibrary.UnlitTemplateName, ShadingModel = MaterialShadingModel.Unlit, Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = new Vector4(0.25f, 0.75f, 0.5f, 1f) } });

        renderer.Scene.AddInstance(quad, opaqueMat, Matrix4x4.CreateTranslation(-1.5f, 0f, 0f));
        renderer.Scene.AddInstance(quad, cutoutMat, Matrix4x4.CreateTranslation(-0.5f, 0f, 0f));
        renderer.Scene.AddInstance(quad, emissiveMat, Matrix4x4.CreateTranslation(0.5f, 0f, 0f));
        renderer.Scene.AddInstance(quad, unlitMat, Matrix4x4.CreateTranslation(1.5f, 0f, 0f));

        host.RunFrames(2);
        byte[] litRgba = ReadBackbuffer(host, out uint w, out uint h);

        var pOpaque = ProjectWorldToPixel(renderer.Scene.Camera, new Vector3(-1.5f, 0f, 0f), w, h);
        var pCutoutHole = ProjectWorldToPixel(renderer.Scene.Camera, new Vector3(-0.7f, 0f, 0f), w, h);
        var pCutoutBgRef = ProjectWorldToPixel(renderer.Scene.Camera, new Vector3(-0.7f, 0.6f, 0f), w, h);
        var pCutoutSolid = ProjectWorldToPixel(renderer.Scene.Camera, new Vector3(-0.3f, 0f, 0f), w, h);
        var pEmissive = ProjectWorldToPixel(renderer.Scene.Camera, new Vector3(0.5f, 0f, 0f), w, h);
        var pUnlit = ProjectWorldToPixel(renderer.Scene.Camera, new Vector3(1.5f, 0f, 0f), w, h);

        var pBg = Pixel(litRgba, w, pCutoutBgRef.X, pCutoutBgRef.Y);

        var cOpaque = Pixel(litRgba, w, pOpaque.X, pOpaque.Y);
        var cCutoutHole = Pixel(litRgba, w, pCutoutHole.X, pCutoutHole.Y);
        var cCutoutSolid = Pixel(litRgba, w, pCutoutSolid.X, pCutoutSolid.Y);
        var cEmissive = Pixel(litRgba, w, pEmissive.X, pEmissive.Y);
        var cUnlitLit = Pixel(litRgba, w, pUnlit.X, pUnlit.Y);

        // Cutout hole shows clear color through; solid side is yellow
        Assert.InRange(Math.Abs(cCutoutHole.R - pBg.R), 0, 2);
        Assert.InRange(Math.Abs(cCutoutHole.G - pBg.G), 0, 2);
        Assert.InRange(Math.Abs(cCutoutHole.B - pBg.B), 0, 2);
        Assert.True(cCutoutSolid.R > cCutoutHole.R + 40 && cCutoutSolid.G > cCutoutHole.G + 40,
            $"Expected cutout solid side to be bright yellow, got RGB=({cCutoutSolid.R},{cCutoutSolid.G},{cCutoutSolid.B})");

        // Emissive luminance > lit opaque reference
        Assert.True(Luma(cEmissive) > Luma(cOpaque) + 30f,
            $"Expected emissive luma ({Luma(cEmissive):F1}) > opaque luma ({Luma(cOpaque):F1}) + 30.");

        // Unlit is completely independent of light intensity (within +/-2/255)
        renderer.Scene.SunLight.Intensity = 0f;
        host.RunFrames(2);
        byte[] darkRgba = ReadBackbuffer(host, out w, out h);
        var cUnlitDark = Pixel(darkRgba, w, pUnlit.X, pUnlit.Y);

        Assert.InRange(Math.Abs(cUnlitLit.R - cUnlitDark.R), 0, 2);
        Assert.InRange(Math.Abs(cUnlitLit.G - cUnlitDark.G), 0, 2);
        Assert.InRange(Math.Abs(cUnlitLit.B - cUnlitDark.B), 0, 2);
        Assert.True(cUnlitDark.G > cUnlitDark.B && cUnlitDark.B > cUnlitDark.R,
            $"Expected unlit green>blue>red matching (0.25, 0.75, 0.5), got RGB=({cUnlitDark.R},{cUnlitDark.G},{cUnlitDark.B})");
    }

    // E2E 4: Permutation steady state - 4 materials x skinned & static meshes, 120 warmup frames, 0 B allocs & MissCount unchanged
    [Fact]
    public void PermutationSteadyState_FourMaterials_SkinnedAndStatic_ZeroAlloc()
    {
        using IAibouHost host = CreateWarpHost();
        host.Start();
        var content = host.Services.GetRequiredService<ContentManager>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();

        renderer.Scene.Camera = MakeCamera(new Vector3(0f, 0f, 5f), Vector3.Zero);
        var staticMesh = content.RegisterMesh(CreateVerticalQuad(0.6f, 0.6f, skinned: false));
        var skinnedMesh = content.RegisterMesh(CreateVerticalQuad(0.6f, 0.6f, skinned: true));

        AssetHandle<AibouMaterial>[] mats =
        [
            content.RegisterMaterial(new AibouMaterial { Name = "MatStd", Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = new Vector4(0.8f, 0.2f, 0.2f, 1f) } }),
            content.RegisterMaterial(new AibouMaterial { Name = "MatMToon", ShadingModel = MaterialShadingModel.MToon, Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = new Vector4(0.2f, 0.8f, 0.2f, 1f) } }),
            content.RegisterMaterial(new AibouMaterial { Name = "MatUnlit", ShadingModel = MaterialShadingModel.Unlit, Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = new Vector4(0.2f, 0.2f, 0.8f, 1f) } }),
            content.RegisterMaterial(new AibouMaterial { Name = "MatTrans", BlendMode = MaterialBlendMode.AlphaBlend, Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = new Vector4(0.8f, 0.8f, 0.2f, 0.5f) } })
        ];

        for (int i = 0; i < mats.Length; i++)
        {
            renderer.Scene.AddInstance(staticMesh, mats[i], Matrix4x4.CreateTranslation(-1.5f + i, 0.6f, 0f));
            renderer.Scene.AddInstance(skinnedMesh, mats[i], Matrix4x4.CreateTranslation(-1.5f + i, -0.6f, 0f));
        }

        host.RunFrames(120);
        int missesAfterWarmup = renderer.ShaderLibrary!.Pipelines.MissCount;

        AllocationGate.AssertZeroTotalAllocations(() => host.RunFrames(10));
        Assert.Equal(missesAfterWarmup, renderer.ShaderLibrary.Pipelines.MissCount);
    }

    // E2E 5: Mesh shader AS->MS->PS DispatchMesh(2, 1, 1) drawing 2 colored triangles
    [Fact]
    public void MeshShader_AS_MS_PS_DispatchMesh_DrawsTwoColoredTriangles()
    {
        using var device = new D3D12RhiDevice(new D3D12RhiOptions
        {
            InitialWidth = 64,
            InitialHeight = 64,
            AdapterPreference = RhiAdapterPreference.HighPerformance
        });

        if (device.Capabilities.MeshShaderTier < 1)
        {
            return;
        }

        VerifyMeshDispatch(device, new DxcShaderCompiler());
    }

    internal static void VerifyMeshDispatch(IRhiDevice device, IShaderCompiler compiler)
    {
        const string meshHlsl = """
            struct Payload
            {
                uint MeshletId;
            };

            struct MeshVert
            {
                float4 Position : SV_Position;
                float4 Color    : COLOR0;
            };

            groupshared Payload s_Payload;

            [numthreads(1, 1, 1)]
            void MainAS(uint gid : SV_GroupID)
            {
                s_Payload.MeshletId = gid;
                DispatchMesh(1, 1, 1, s_Payload);
            }

            [numthreads(1, 1, 1)]
            [outputtopology("triangle")]
            void MainMS(
                uint gtid : SV_GroupThreadID,
                in payload Payload payload,
                out vertices MeshVert verts[3],
                out indices uint3 tris[1])
            {
                SetMeshOutputCounts(3, 1);
                if (gtid == 0)
                {
                    if (payload.MeshletId == 0)
                    {
                        verts[0].Position = float4(-0.9, -0.5, 0.5, 1.0);
                        verts[1].Position = float4(-0.1, -0.5, 0.5, 1.0);
                        verts[2].Position = float4(-0.5,  0.5, 0.5, 1.0);
                        verts[0].Color = verts[1].Color = verts[2].Color = float4(1.0, 0.0, 0.0, 1.0);
                    }
                    else
                    {
                        verts[0].Position = float4(0.1, -0.5, 0.5, 1.0);
                        verts[1].Position = float4(0.9, -0.5, 0.5, 1.0);
                        verts[2].Position = float4(0.5,  0.5, 0.5, 1.0);
                        verts[0].Color = verts[1].Color = verts[2].Color = float4(0.0, 1.0, 0.0, 1.0);
                    }
                    tris[0] = uint3(0, 1, 2);
                }
            }

            float4 MainPS(MeshVert input) : SV_Target
            {
                return input.Color;
            }
            """;

        byte[] asBytes = compiler.Compile(new ShaderCompileRequest("MeshTest_AS", meshHlsl, "MainAS", ShaderStage.Amplification, TargetProfile: "6_5")).Bytecode;
        byte[] msBytes = compiler.Compile(new ShaderCompileRequest("MeshTest_MS", meshHlsl, "MainMS", ShaderStage.Mesh, TargetProfile: "6_5")).Bytecode;
        byte[] psBytes = compiler.Compile(new ShaderCompileRequest("MeshTest_PS", meshHlsl, "MainPS", ShaderStage.Pixel, TargetProfile: "6_5")).Bytecode;

        RhiTextureHandle rt = device.CreateTexture(new RhiTextureDesc(
            64, 64, RhiFormat.R8G8B8A8_UNorm, RhiTextureUsage.RenderTarget | RhiTextureUsage.CopySrc));

        RhiPipelineHandle pso = device.CreateMeshPipeline(new RhiMeshPipelineDesc
        {
            AmplificationShaderBytecode = asBytes,
            MeshShaderBytecode = msBytes,
            PixelShaderBytecode = psBytes,
            ColorTargetFormats = [RhiFormat.R8G8B8A8_UNorm],
            DepthTargetFormat = RhiFormat.Unknown,
            DepthMode = RhiDepthMode.Disabled,
            CullMode = RhiCullMode.None,
            BlendMode = RhiBlendMode.Opaque,
            DebugName = "MeshTest_PSO"
        });

        device.BeginFrame();
        IRhiCommandList cmd = device.AcquireCommandList(RhiQueueType.Graphics);
        cmd.ResourceBarrier([RhiResourceBarrier.Transition(rt, RhiResourceState.Common, RhiResourceState.RenderTarget)]);
        cmd.SetRenderTargets([rt], RhiTextureHandle.Invalid);
        cmd.SetViewport(new RhiViewport(0, 0, 64, 64));
        cmd.SetScissor(new RhiScissorRect(0, 0, 64, 64));
        cmd.ClearRenderTarget(rt, new Aibou.Core.Math.Color4(0f, 0f, 0.8f, 1f));
        cmd.SetPipeline(pso);
        cmd.DispatchMesh(2, 1, 1);
        device.Submit(cmd);
        device.Present(false);
        device.WaitIdle();

        byte[] rgba = new byte[64 * 64 * 4];
        Assert.True(device.TryReadbackTexture2D(rt, rgba, out uint rw, out uint rh));
        Assert.Equal(64u, rw);
        Assert.Equal(64u, rh);

        // Left triangle center (~x=16, y=32) should be red
        var pLeft = Pixel(rgba, rw, 16, 32);
        // Right triangle center (~x=48, y=32) should be green
        var pRight = Pixel(rgba, rw, 48, 32);
        // Background top-center (~x=32, y=4) should be clear blue
        var pBg = Pixel(rgba, rw, 32, 4);

        Assert.True(pLeft.R >= 245 && pLeft.G <= 10 && pLeft.B <= 10, $"Expected red left triangle, got RGB=({pLeft.R},{pLeft.G},{pLeft.B})");
        Assert.True(pRight.G >= 245 && pRight.R <= 10 && pRight.B <= 10, $"Expected green right triangle, got RGB=({pRight.R},{pRight.G},{pRight.B})");
        Assert.True(pBg.B >= 190 && pBg.R <= 10 && pBg.G <= 10, $"Expected blue background, got RGB=({pBg.R},{pBg.G},{pBg.B})");

        device.DestroyPipeline(pso);
        device.DestroyTexture(rt);
    }
}
