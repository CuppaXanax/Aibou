using System.Drawing;
using System.Numerics;
using Aibou.Core.Deformation;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Rendering;
using Aibou.Rendering.Passes;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.Rendering.Sprites;
using Aibou.RHI;
using Aibou.RHI.D3D12;
using Aibou.Shaders;
using Aibou.Shaders.Contracts;
using Aibou.UnitTests;
using Xunit;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
[Collection("AllocationGate")]
public sealed class MultiViewStencilRendererTests
{
    private static ShaderEntryReference EntryReference(GeneratedShaderModule module, string entryName)
    {
        GeneratedShaderEntry entry = module.Entries.Single(candidate => candidate.Name == entryName);
        return new ShaderEntryReference(Guid.Parse(module.Contract!.AssetId), Guid.Parse(entry.AssetId), entry.Stage);
    }

    private sealed class ScreenViewColorPass : IRenderPass
    {
        private RenderGraphResourceId _backBuffer;

        public string Name => "ScreenViewColorPass";
        public RenderPassStage Stage => RenderPassStage.Overlay;
        public int Order => -200;
        public RenderPassScope Scope => RenderPassScope.PerView;

        public void Setup(RenderGraphBuilder builder)
        {
            _backBuffer = builder.FindTexture("BackBuffer");
            builder.UseTexture(_backBuffer, RHIResourceState.RenderTarget);
        }

        public void Execute(RenderGraphContext context)
        {
            Color4 color = context.ViewIndex switch
            {
                -1 or 0 => new Color4(1f, 0f, 0f, 1f),
                1 => new Color4(0f, 1f, 0f, 1f),
                2 => new Color4(0f, 0f, 1f, 1f),
                _ => new Color4(1f, 1f, 0f, 1f)
            };
            context.CommandList.ClearRenderTarget(context.GetTexture(_backBuffer), color);
        }
    }

    private static AibouMesh CreateQuadMesh(float halfSize, float z, bool skinned = false)
    {
        var weights = skinned ? new Vector4(1f, 0f, 0f, 0f) : Vector4.Zero;
        return new AibouMesh
        {
            Name = skinned ? "SkinnedQuad" : "Quad",
            Vertices =
            [
                new AibouVertex { Position = new(-halfSize, -halfSize, z), Normal = Vector3.UnitZ, TexCoord = new(0, 1), BoneWeights = weights },
                new AibouVertex { Position = new( halfSize, -halfSize, z), Normal = Vector3.UnitZ, TexCoord = new(1, 1), BoneWeights = weights },
                new AibouVertex { Position = new( halfSize,  halfSize, z), Normal = Vector3.UnitZ, TexCoord = new(1, 0), BoneWeights = weights },
                new AibouVertex { Position = new(-halfSize,  halfSize, z), Normal = Vector3.UnitZ, TexCoord = new(0, 0), BoneWeights = weights },
            ],
            Indices = [0, 1, 2, 0, 2, 3],
            Bounds = new BoundingBox(new(-halfSize, -halfSize, z - 0.1f), new(halfSize, halfSize, z + 0.1f))
        };
    }

    private sealed class DualPoseDeformationProvider : IDeformationProvider
    {
        private readonly Matrix4x4[] _poseA = [Matrix4x4.CreateTranslation(-1.4f, 0f, 0f)];
        private readonly Matrix4x4[] _poseB = [Matrix4x4.CreateTranslation(1.4f, 0f, 0f)];

        public bool TryGetDeformation(DeformationHandle handle, out DeformationFrameData data)
        {
            if (handle.Value == 1)
            {
                data = new DeformationFrameData(_poseA, _poseA, ReadOnlySpan<float>.Empty, ReadOnlySpan<float>.Empty, new BoundingSphere(Vector3.Zero, 4f), 1);
                return true;
            }

            if (handle.Value == 2)
            {
                data = new DeformationFrameData(_poseB, _poseB, ReadOnlySpan<float>.Empty, ReadOnlySpan<float>.Empty, new BoundingSphere(Vector3.Zero, 4f), 1);
                return true;
            }
            data = default;
            return false;
        }
    }

    private sealed class MorphDeformationProvider : IDeformationProvider
    {
        private readonly float[] _current = [0f];
        private readonly float[] _previous = [0f];

        public float Weight
        {
            set
            {
                _previous[0] = _current[0];
                _current[0] = value;
            }
        }

        public bool TryGetDeformation(DeformationHandle handle, out DeformationFrameData data)
        {
            data = new DeformationFrameData(ReadOnlySpan<Matrix4x4>.Empty,
                ReadOnlySpan<Matrix4x4>.Empty, _current, _previous,
                new BoundingSphere(Vector3.Zero, 3f), 1);
            return handle.IsValid;
        }
    }

    [Fact]
    public void MorphTargetDeltas_MovePixelsWithAnimatedWeight()
    {
        var deform = new MorphDeformationProvider();
        using IAibouHost host = AibouHostBuilder.Create()
            .UseD3D12RHI(o =>
            {
                o.InitialWidth = MaterialShaderE2ETests.Size;
                o.InitialHeight = MaterialShaderE2ETests.Size;
                o.AdapterPreference = RHIAdapterPreference.Software;
            })
            .AddContentSystem()
            .AddSingleton<IDeformationProvider>(deform)
            .AddStandard3DRenderer(o =>
            {
                o.Width = MaterialShaderE2ETests.Size;
                o.Height = MaterialShaderE2ETests.Size;
                o.EnableSky = false;
                o.EnableSsao = false;
                o.EnableProbeGi = false;
                o.EnableTemporalJitter = false;
            })
            .Build();
        host.Start();
        var content = host.Services.GetRequiredService<ContentManager>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var quad = CreateQuadMesh(0.35f, 0f);
        var mesh = content.RegisterMesh(new AibouMesh
        {
            Name = "MorphQuad",
            Vertices = quad.Vertices,
            Indices = quad.Indices,
            Bounds = quad.Bounds,
            MorphTargets =
            [
                new AibouMorphTarget
                {
                    PositionDeltas = [Vector3.UnitX, Vector3.UnitX, Vector3.UnitX, Vector3.UnitX],
                    NormalDeltas = [Vector3.Zero, Vector3.Zero, Vector3.Zero, Vector3.Zero]
                }
            ]
        });
        var mat = content.RegisterMaterial(new AibouMaterial
        { Name = "MorphRed", ShadingModel = MaterialShadingModel.Unlit, Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = new Vector4(1f, 0f, 0f, 1f) } });
        renderer.Scene.Camera = MaterialShaderE2ETests.MakeCamera(new Vector3(0, 0, 3), Vector3.Zero);
        renderer.Scene.AddInstance(mesh, mat, Matrix4x4.Identity, deformation: new DeformationHandle(1));
        host.RunFrames(2);
        byte[] before = MaterialShaderE2ETests.ReadBackbuffer(host, out uint width, out _);
        var centered = MaterialShaderE2ETests.Pixel(before, width, 64, 64);
        Assert.True(centered.R > centered.B + 40);

        deform.Weight = 1f;
        host.RunFrames(2);
        byte[] after = MaterialShaderE2ETests.ReadBackbuffer(host, out width, out _);
        var oldPosition = MaterialShaderE2ETests.Pixel(after, width, 64, 64);
        var movedPosition = MaterialShaderE2ETests.ProjectWorldToPixel(
            renderer.Scene.Camera, Vector3.UnitX, width, width);
        var moved = MaterialShaderE2ETests.Pixel(after, width, movedPosition.X, movedPosition.Y);
        Assert.True(oldPosition.B > oldPosition.R);
        Assert.True(moved.R > moved.B + 40);
    }

    private sealed class StencilMaskPrePass(IRHIDevice device, IShaderCompiler shaderCompiler, uint width, uint height) : IRenderPass
    {
        private RenderGraphResourceId _depth;
        private RHIPipelineHandle _maskPipeline;

        public string Name => "StencilMaskPrePass";
        public RenderPassStage Stage => (RenderPassStage)50;

        public void Setup(RenderGraphBuilder builder)
        {
            _depth = builder.DeclareTransientTexture("SceneDepth", new RHITextureDesc(
                width, height, RHIFormat.D24_UNorm_S8_UInt, RHITextureUsage.DepthStencil, DebugName: "SceneDepth"));
            builder.UseTexture(_depth, RHIResourceState.DepthWrite);
        }

        public void Execute(RenderGraphContext context)
        {
            if (!_maskPipeline.IsValid)
            {
                GeneratedShaderModule postProcess = BuiltInShaders.PostProcess;
                var vs = postProcess.CompileShader(device, shaderCompiler, EntryReference(postProcess, "PostVS"), "Mask_VS");
                var ps = postProcess.CompileShader(device, shaderCompiler, EntryReference(postProcess, "PostPS"), "Mask_PS");
                _maskPipeline = device.CreateGraphicsPipeline(new RHIGraphicsPipelineDesc
                {
                    VertexShaderBytecode = vs.Bytecode,
                    PixelShaderBytecode = ps.Bytecode,
                    ColorTargetFormats = [],
                    DepthTargetFormat = RHIFormat.D24_UNorm_S8_UInt,
                    CullMode = RHICullMode.None,
                    DepthMode = RHIDepthMode.Disabled,
                    ColorWriteEnabled = false,
                    Stencil = new RHIStencilDesc
                    {
                        Enabled = true,
                        ReadMask = 0xFF,
                        WriteMask = 0xFF,
                        Compare = RHICompareFunc.Always,
                        PassOp = RHIStencilOp.Replace,
                        FailOp = RHIStencilOp.Keep,
                        DepthFailOp = RHIStencilOp.Keep
                    },
                    DebugName = "TestStencilMaskPipeline"
                });
            }

            var depthTex = context.GetTexture(_depth);
            var cmd = context.CommandList;
            cmd.SetRenderTargets([], depthTex);
            cmd.ClearDepthStencil(depthTex, 1.0f, 0);
            // Write stencil = 1 strictly inside the central 64x64 rectangle of the 128x128 target
            cmd.SetViewport(new RHIViewport(32, 32, 64, 64));
            cmd.SetScissor(new RHIScissorRect(32, 32, 96, 96));
            cmd.SetPipeline(_maskPipeline);
            cmd.SetStencilReference(1);
            cmd.DrawInstanced(3);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MainGeometryPass_StencilMaskedMultiView_RendersDistinctPixelsInsidePortalMask(bool depthPrePass)
    {
        const uint W = 128;
        const uint H = 128;

        using IAibouHost host = AibouHostBuilder.Create()
            .UseD3D12RHI(o =>
            {
                o.InitialWidth = W;
                o.InitialHeight = H;
                o.AdapterPreference = RHIAdapterPreference.Software;
            })
            .AddContentSystem()
            .AddStandard3DRenderer(o =>
            {
                o.Width = W;
                o.Height = H;
                o.EnableDepthPrePass = depthPrePass;
            })
            .AddRenderPass(sp => new StencilMaskPrePass(
                sp.GetRequiredService<IRHIDevice>(),
                sp.GetRequiredService<IShaderCompiler>(),
                W, H))
            .Build();

        host.Start();
        var rhi = host.Services.GetRequiredService<IRHIDevice>();
        var content = host.Services.GetRequiredService<ContentManager>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();

        renderer.Scene.Camera = new CameraState
        {
            Position = new Vector3(0, 0, 5),
            Target = Vector3.Zero,
            Up = Vector3.UnitY,
            FovYRadians = MathF.PI / 3f,
            NearPlane = 0.1f,
            FarPlane = 50f,
            ViewportWidth = W,
            ViewportHeight = H
        };
        renderer.Scene.Camera.UpdateMatrices(0, enableJitter: false);
        renderer.Scene.PreserveMainDepthStencil = true;

        // Layer 1 (bit 0): Main world blue wall at z=0
        // Layer 2 (bit 1): Portal destination bright red wall at z=0.5 (closer, masked strictly to stencil == 1)
        var blueQuad = content.RegisterMesh(CreateQuadMesh(4.0f, 0.0f));
        var redQuad = content.RegisterMesh(CreateQuadMesh(4.0f, 0.5f));
        var blueMat = content.RegisterMaterial(new AibouMaterial { Name = "Blue", Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = new(0.1f, 0.2f, 1.0f, 1f), [MaterialParameterNames.Emissive] = new Vector4(0.05f, 0.1f, 0.9f, 0f) } });
        var redMat = content.RegisterMaterial(new AibouMaterial { Name = "Red", Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = new(1.0f, 0.1f, 0.1f, 1f), [MaterialParameterNames.Emissive] = new Vector4(0.95f, 0.05f, 0.05f, 0f) } });

        renderer.Scene.AddInstance(blueQuad, blueMat, Matrix4x4.Identity, viewMask: 1u << 0);
        renderer.Scene.AddInstance(redQuad, redMat, Matrix4x4.Identity, viewMask: 1u << 1);

        var baseView = RenderView.FromCamera(in renderer.Scene.Camera);
        renderer.Scene.ViewCount = 2;
        renderer.Scene.Views[0] = baseView with { CullMask = 1u << 0, Flags = RenderViewFlags.None };
        renderer.Scene.Views[1] = baseView with
        {
            CullMask = 1u << 1,
            StencilRef = 1,
            Flags = RenderViewFlags.StencilTestEqual | RenderViewFlags.NoMotionVectors
        };

        host.RunFrames(4);

        byte[] rgba = new byte[W * H * 4];
        Assert.True(rhi.TryReadbackTexture2D(rhi.GetBackBufferTexture(), rgba, out uint rw, out uint rh));
        Assert.Equal(W, rw);
        Assert.Equal(H, rh);

        // Center pixel (64, 64) inside stencil == 1 must be predominantly RED
        int centerIdx = (int)((64 * W + 64) * 4);
        Assert.True(rgba[centerIdx] > rgba[centerIdx + 2] + 60,
            $"Expected center pixel inside stencil mask to be red, got RGBA=({rgba[centerIdx]},{rgba[centerIdx + 1]},{rgba[centerIdx + 2]},{rgba[centerIdx + 3]})");

        // Corner pixel (8, 8) outside stencil == 1 must remain predominantly BLUE
        int cornerIdx = (int)((8 * W + 8) * 4);
        Assert.True(rgba[cornerIdx + 2] > rgba[cornerIdx] + 60,
            $"Expected outer pixel outside stencil mask to be blue, got RGBA=({rgba[cornerIdx]},{rgba[cornerIdx + 1]},{rgba[cornerIdx + 2]},{rgba[cornerIdx + 3]})");
    }

    [Fact]
    public void MultiViewRenderer_ThreeViewsAndShadowPass_ZeroSteadyStateManagedAllocations()
    {
        using IAibouHost host = AibouHostBuilder.Create()
            .UseD3D12RHI(o =>
            {
                o.InitialWidth = 128;
                o.InitialHeight = 128;
                o.AdapterPreference = RHIAdapterPreference.Software;
            })
            .AddContentSystem()
            .AddStandard3DRenderer(o =>
            {
                o.Width = 128;
                o.Height = 128;
            })
            .Build();

        host.Start();
        var content = host.Services.GetRequiredService<ContentManager>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();

        var quad = content.RegisterMesh(CreateQuadMesh(1.0f, 0f));
        var mat = content.RegisterMaterial(new AibouMaterial { Name = "Default", Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = Vector4.One } });
        renderer.Scene.AddInstance(quad, mat, Matrix4x4.Identity);

        renderer.Scene.Camera.ViewportWidth = 128;
        renderer.Scene.Camera.ViewportHeight = 128;
        renderer.Scene.Camera.UpdateMatrices(0, enableJitter: false);
        var baseView = RenderView.FromCamera(in renderer.Scene.Camera);

        renderer.Scene.ViewCount = 3;
        renderer.Scene.Views[0] = baseView;
        renderer.Scene.Views[1] = baseView with { Flags = RenderViewFlags.NoMotionVectors };
        renderer.Scene.Views[2] = baseView with { Flags = RenderViewFlags.NoMotionVectors };

        AllocationGate.AssertZeroTotalAllocations(() => host.RunFrames(1), warmupFrames: 15, measuredFrames: 30);
    }

    [Fact]
    public void SkinnedMeshRenderer_TwoDistinctInstancesWithDifferentPoses_RenderDistinctPixelRegions()
    {
        const uint W = 128;
        const uint H = 128;

        using IAibouHost host = AibouHostBuilder.Create()
            .AddSingleton<IDeformationProvider>(new DualPoseDeformationProvider())
            .UseD3D12RHI(o =>
            {
                o.InitialWidth = W;
                o.InitialHeight = H;
                o.AdapterPreference = RHIAdapterPreference.Software;
            })
            .AddContentSystem()
            .AddStandard3DRenderer(o =>
            {
                o.Width = W;
                o.Height = H;
            })
            .Build();

        host.Start();
        var rhi = host.Services.GetRequiredService<IRHIDevice>();
        var content = host.Services.GetRequiredService<ContentManager>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();

        renderer.Scene.Camera = new CameraState
        {
            Position = new Vector3(0, 0, 5),
            Target = Vector3.Zero,
            Up = Vector3.UnitY,
            FovYRadians = MathF.PI / 3f,
            NearPlane = 0.1f,
            FarPlane = 50f,
            ViewportWidth = W,
            ViewportHeight = H
        };

        var skinnedQuad = content.RegisterMesh(CreateQuadMesh(0.75f, 0f, skinned: true));
        var redMat = content.RegisterMaterial(new AibouMaterial { Name = "SkinRed", Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = new(1, 0, 0, 1), [MaterialParameterNames.Emissive] = new Vector4(0.95f, 0.05f, 0.05f, 0f) } });
        var greenMat = content.RegisterMaterial(new AibouMaterial { Name = "SkinGreen", Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = new(0, 1, 0, 1), [MaterialParameterNames.Emissive] = new Vector4(0.05f, 0.95f, 0.05f, 0f) } });

        // Both instances share the exact same world matrix (Identity); only their partitioned bone palettes move them left vs. right!
        renderer.Scene.AddInstance(skinnedQuad, redMat, Matrix4x4.Identity, deformation: new DeformationHandle(1));
        renderer.Scene.AddInstance(skinnedQuad, greenMat, Matrix4x4.Identity, deformation: new DeformationHandle(2));

        host.RunFrames(4);

        byte[] rgba = new byte[W * H * 4];
        Assert.True(rhi.TryReadbackTexture2D(rhi.GetBackBufferTexture(), rgba, out _, out _));

        // Left region (x=32, y=64) should be RED (pose A: translated -1.4 X)
        int leftIdx = (int)((64 * W + 32) * 4);
        int centerIdx = (int)((64 * W + 64) * 4);
        int rightIdx = (int)((64 * W + 96) * 4);
        Assert.True(rgba[leftIdx] > rgba[leftIdx + 1] + 50,
            $"Expected left skinned instance to be red, got L=({rgba[leftIdx]},{rgba[leftIdx + 1]},{rgba[leftIdx + 2]}), C=({rgba[centerIdx]},{rgba[centerIdx + 1]},{rgba[centerIdx + 2]}), R=({rgba[rightIdx]},{rgba[rightIdx + 1]},{rgba[rightIdx + 2]})");

        // Right region (x=96, y=64) should be GREEN (pose B: translated +1.4 X)
        Assert.True(rgba[rightIdx + 1] > rgba[rightIdx] + 50,
            $"Expected right skinned instance to be green, got L=({rgba[leftIdx]},{rgba[leftIdx + 1]},{rgba[leftIdx + 2]}), C=({rgba[centerIdx]},{rgba[centerIdx + 1]},{rgba[centerIdx + 2]}), R=({rgba[rightIdx]},{rgba[rightIdx + 1]},{rgba[rightIdx + 2]})");
    }

    [Fact]
    public void MainGeometryPass_PointAndSpotLights_IlluminateDarkScene()
    {
        const uint W = 128;
        const uint H = 128;

        using IAibouHost host = AibouHostBuilder.Create()
            .UseD3D12RHI(o =>
            {
                o.InitialWidth = W;
                o.InitialHeight = H;
                o.AdapterPreference = RHIAdapterPreference.Software;
            })
            .AddContentSystem()
            .AddStandard3DRenderer(o =>
            {
                o.Width = W;
                o.Height = H;
            })
            .Build();

        host.Start();
        var rhi = host.Services.GetRequiredService<IRHIDevice>();
        var content = host.Services.GetRequiredService<ContentManager>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();

        renderer.Scene.Camera = new CameraState
        {
            Position = new Vector3(0, 0, 4),
            Target = Vector3.Zero,
            Up = Vector3.UnitY,
            FovYRadians = MathF.PI / 3f,
            NearPlane = 0.1f,
            FarPlane = 50f,
            ViewportWidth = W,
            ViewportHeight = H
        };
        // Turn off directional sun light so only local lights contribute
        renderer.Scene.SunLight = new DirectionalLight { Direction = new Vector3(0, -1, 0), Color = Vector3.Zero, Intensity = 0f };

        var wall = content.RegisterMesh(CreateQuadMesh(3.5f, 0f));
        var whiteMat = content.RegisterMaterial(new AibouMaterial { Name = "WhiteWall", Scalars = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.Roughness] = 0.9f }, Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = Vector4.One } });
        renderer.Scene.AddInstance(wall, whiteMat, Matrix4x4.Identity);

        host.RunFrames(4);
        byte[] darkRgba = new byte[W * H * 4];
        Assert.True(rhi.TryReadbackTexture2D(rhi.GetBackBufferTexture(), darkRgba, out _, out _));

        // Add a bright red PointLight and a bright green SpotLight aimed at the wall
        renderer.Scene.PointLights[0] = new PointLight
        {
            Position = new Vector3(-0.6f, 0f, 1.5f),
            Range = 8.0f,
            Color = new Vector3(1f, 0.05f, 0.05f),
            Intensity = 12.0f
        };
        renderer.Scene.PointLightCount = 1;

        renderer.Scene.SpotLights[0] = new SpotLight
        {
            Position = new Vector3(0.6f, 0f, 1.8f),
            Range = 10.0f,
            Direction = new Vector3(0f, 0f, -1f),
            InnerCosAngle = MathF.Cos(0.35f),
            OuterCosAngle = MathF.Cos(0.65f),
            Color = new Vector3(0.05f, 1f, 0.05f),
            Intensity = 14.0f
        };
        renderer.Scene.SpotLightCount = 1;

        host.RunFrames(4);
        byte[] litRgba = new byte[W * H * 4];
        Assert.True(rhi.TryReadbackTexture2D(rhi.GetBackBufferTexture(), litRgba, out _, out _));

        int leftIdx = (int)((64 * W + 44) * 4);
        int rightIdx = (int)((64 * W + 84) * 4);

        Assert.True(litRgba[leftIdx] > darkRgba[leftIdx] + 40,
            $"PointLight should significantly brighten red channel: dark={darkRgba[leftIdx]}, lit={litRgba[leftIdx]}");
        Assert.True(litRgba[rightIdx + 1] > darkRgba[rightIdx + 1] + 40,
            $"SpotLight should significantly brighten green channel: dark={darkRgba[rightIdx + 1]}, lit={litRgba[rightIdx + 1]}");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void ScreenViews_CompositeExpectedColoursAtRegionsAndSharedEdges(int viewCount)
    {
        const uint width = 1279;
        const uint height = 719;
        using IAibouHost host = AibouHostBuilder.Create()
            .UseD3D12RHI(o =>
            {
                o.InitialWidth = width;
                o.InitialHeight = height;
                o.AdapterPreference = RHIAdapterPreference.Software;
            })
            .AddStandard3DRenderer(o =>
            {
                o.Width = width;
                o.Height = height;
                o.UseDefault3DPasses = false;
                o.ClearColor = new Color4(0f, 0f, 0f, 1f);
            })
            .AddRenderPass(_ => new ScreenViewColorPass())
            .Build();

        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var rhi = host.Services.GetRequiredService<IRHIDevice>();
        host.RunFrames(1);
        byte[] emptyFrame = ReadBackbuffer(rhi, width, height);

        renderer.ScreenViews.Add(CreateScreenCamera(width, height), new RectangleF(0f, 0f, 1f, 1f));
        host.RunFrames(1);
        byte[] singleViewFrame = ReadBackbuffer(rhi, width, height);
        AssertPixel(singleViewFrame, width, width / 2, height / 2, 255, 0, 0);
        Assert.Equal(emptyFrame, singleViewFrame);

        renderer.ScreenViews.Clear();
        SplitScreenLayout layout = SplitScreenLayouts.ForPlayerCount(viewCount);
        for (int i = 0; i < viewCount; i++)
        {
            renderer.ScreenViews.Add(CreateScreenCamera(width, height), SplitScreenLayouts.GetViewport(layout, i));
        }

        host.RunFrames(1);
        byte[] splitFrame = ReadBackbuffer(rhi, width, height);
        if (viewCount == 2)
        {
            AssertPixel(splitFrame, width, 100, 100, 255, 0, 0);
            AssertPixel(splitFrame, width, 1000, 100, 0, 255, 0);
            AssertPixel(splitFrame, width, 638, 100, 255, 0, 0);
            AssertPixel(splitFrame, width, 639, 100, 0, 255, 0);
        }
        else
        {
            AssertPixel(splitFrame, width, 100, 100, 255, 0, 0);
            AssertPixel(splitFrame, width, 1000, 100, 0, 255, 0);
            AssertPixel(splitFrame, width, 100, 600, 0, 0, 255);
            AssertPixel(splitFrame, width, 1000, 600, 255, 255, 0);
            AssertPixel(splitFrame, width, 638, 100, 255, 0, 0);
            AssertPixel(splitFrame, width, 639, 100, 0, 255, 0);
            AssertPixel(splitFrame, width, 100, 358, 255, 0, 0);
            AssertPixel(splitFrame, width, 100, 359, 0, 0, 255);
        }

        renderer.ScreenViews.Clear();
        host.RunFrames(1);
        Assert.Equal(emptyFrame, ReadBackbuffer(rhi, width, height));
    }

    [Fact]
    public void ScreenViews_ClearTargetsEachFrameAndClearUncoveredOutput()
    {
        const uint width = 128;
        const uint height = 64;
        var clearColor = new Color4(0f, 0f, 0.25f, 1f);
        using IAibouHost host = AibouHostBuilder.Create()
            .UseD3D12RHI(o =>
            {
                o.InitialWidth = width;
                o.InitialHeight = height;
                o.AdapterPreference = RHIAdapterPreference.Software;
            })
            .AddStandard3DRenderer(o =>
            {
                o.Width = width;
                o.Height = height;
                o.UseDefault3DPasses = false;
                o.ClearColor = clearColor;
                o.AddSprites();
            })
            .Build();

        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        SpriteBatch sprites = renderer.GetFeature<SpriteRendererFeature>()!.Batch;
        var rhi = host.Services.GetRequiredService<IRHIDevice>();
        renderer.ScreenViews.Add(
            CreateScreenCamera(width / 2, height),
            SplitScreenLayouts.GetViewport(SplitScreenLayout.TwoHorizontal, 0));
        renderer.ScreenViews.Add(
            CreateScreenCamera(width / 2, height),
            SplitScreenLayouts.GetViewport(SplitScreenLayout.TwoHorizontal, 1));

        sprites.Begin();
        sprites.DrawRect(Vector2.Zero, new Vector2(32f, 32f), new Color4(1f, 0f, 0f, 1f));
        sprites.End();
        host.RunFrames(1);
        byte[] drawn = ReadBackbuffer(rhi, width, height);
        AssertPixel(drawn, width, 16, 16, 255, 0, 0);

        host.RunFrames(1);
        byte[] cleared = ReadBackbuffer(rhi, width, height);
        AssertPixel(cleared, width, 16, 16, 0, 0, 64);
        AssertPixel(cleared, width, 48, 48, 0, 0, 64);
        AssertPixel(cleared, width, 96, 32, 0, 0, 64);

        renderer.ScreenViews.Clear();
        renderer.ScreenViews.Add(
            CreateScreenCamera(width, height),
            new RectangleF(0f, 0f, 0.4f, 1f));
        renderer.ScreenViews.Add(
            CreateScreenCamera(width, height),
            new RectangleF(0.6f, 0f, 0.4f, 1f));
        host.RunFrames(1);
        byte[] gapped = ReadBackbuffer(rhi, width, height);
        AssertPixel(gapped, width, 64, 32, 0, 0, 64);
    }

    [Fact]
    public void ScreenViews_TaaHistoryDoesNotBleedBetweenViews()
    {
        const uint width = 128;
        const uint height = 64;
        using IAibouHost host = AibouHostBuilder.Create()
            .UseD3D12RHI(o =>
            {
                o.InitialWidth = width;
                o.InitialHeight = height;
                o.AdapterPreference = RHIAdapterPreference.Software;
            })
            .AddContentSystem()
            .AddStandard3DRenderer(o =>
            {
                o.Width = width;
                o.Height = height;
                o.EnableTaa = true;
                o.EnableTemporalJitter = true;
                o.EnableSky = false;
                o.EnableSsao = false;
                o.EnableProbeGi = false;
            })
            .Build();

        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<ContentManager>();
        var rhi = host.Services.GetRequiredService<IRHIDevice>();
        renderer.Scene.Camera = CreateScreenCamera(width, height);

        var quad = content.RegisterMesh(CreateQuadMesh(1.2f, 0f));
        var red = content.RegisterMaterial(new AibouMaterial
        {
            Name = "TaaHistoryRed",
            ShadingModel = MaterialShadingModel.Unlit,
            Vectors = new(StringComparer.OrdinalIgnoreCase)
            {
                [MaterialParameterNames.BaseColor] = new Vector4(1f, 0f, 0f, 1f),
                [MaterialParameterNames.Emissive] = new Vector4(1f, 0f, 0f, 0f)
            }
        });
        var blue = content.RegisterMaterial(new AibouMaterial
        {
            Name = "TaaHistoryBlue",
            ShadingModel = MaterialShadingModel.Unlit,
            Vectors = new(StringComparer.OrdinalIgnoreCase)
            {
                [MaterialParameterNames.BaseColor] = new Vector4(0f, 0f, 1f, 1f),
                [MaterialParameterNames.Emissive] = new Vector4(0f, 0f, 1f, 0f)
            }
        });
        renderer.Scene.AddInstance(quad, red, Matrix4x4.CreateTranslation(-1.2f, 0f, 0f));
        renderer.Scene.AddInstance(quad, blue, Matrix4x4.CreateTranslation(1.2f, 0f, 0f));
        renderer.ScreenViews.Add(
            CreateScreenCamera(width / 2, height, -1.2f),
            SplitScreenLayouts.GetViewport(SplitScreenLayout.TwoHorizontal, 0));
        renderer.ScreenViews.Add(
            CreateScreenCamera(width / 2, height, 1.2f),
            SplitScreenLayouts.GetViewport(SplitScreenLayout.TwoHorizontal, 1));

        host.RunFrames(6);
        byte[] rgba = ReadBackbuffer(rhi, width, height);
        AssertPixel(rgba, width, 32, 32, 255, 0, 0, tolerance: 32);
        AssertPixel(rgba, width, 96, 32, 0, 0, 255, tolerance: 32);
    }

    [Fact]
    public void UiOverlay_ClipRectRestrictsQueuedQuadToPixelRegion()
    {
        const uint width = 64;
        const uint height = 64;
        using IAibouHost host = AibouHostBuilder.Create()
            .UseD3D12RHI(o =>
            {
                o.InitialWidth = width;
                o.InitialHeight = height;
                o.AdapterPreference = RHIAdapterPreference.Software;
            })
            .AddStandard3DRenderer(o =>
            {
                o.Width = width;
                o.Height = height;
                o.UseDefault3DPasses = false;
                o.ClearColor = new Color4(0f, 0f, 0f, 1f);
            })
            .AddUiOverlay()
            .Build();

        host.Start();
        var rhi = host.Services.GetRequiredService<IRHIDevice>();
        var ui = host.Services.GetRequiredService<UiOverlayPass>();
        ui.SetClipRect(new RectangleF(24f, 24f, 16f, 16f));
        ui.DrawRect(Vector2.Zero, new Vector2(width, height), new Color4(1f, 0f, 0f, 1f));
        host.RunFrames(1);
        byte[] rgba = ReadBackbuffer(rhi, width, height);

        AssertPixel(rgba, width, 32, 32, 255, 0, 0);
        AssertPixel(rgba, width, 8, 8, 0, 0, 0);
        AssertPixel(rgba, width, 24, 32, 255, 0, 0);
        AssertPixel(rgba, width, 40, 32, 0, 0, 0);
    }

    private static CameraState CreateScreenCamera(uint width, uint height, float targetX = 0f)
    {
        var camera = new CameraState
        {
            Position = new Vector3(targetX, 0f, 4f),
            Target = new Vector3(targetX, 0f, 0f),
            Up = Vector3.UnitY,
            FovYRadians = MathF.PI / 3f,
            NearPlane = 0.1f,
            FarPlane = 50f,
            ViewportWidth = width,
            ViewportHeight = height
        };
        camera.UpdateMatrices(0, enableJitter: false);
        return camera;
    }

    private static byte[] ReadBackbuffer(IRHIDevice rhi, uint width, uint height)
    {
        byte[] rgba = new byte[width * height * 4];
        Assert.True(rhi.TryReadbackTexture2D(rhi.GetBackBufferTexture(), rgba, out uint actualWidth, out uint actualHeight));
        Assert.Equal(width, actualWidth);
        Assert.Equal(height, actualHeight);
        return rgba;
    }

    private static void AssertPixel(
        byte[] rgba,
        uint width,
        uint x,
        uint y,
        byte red,
        byte green,
        byte blue,
        int tolerance = 8)
    {
        int index = checked((int)((y * width + x) * 4));
        Assert.InRange(Math.Abs(rgba[index] - red), 0, tolerance);
        Assert.InRange(Math.Abs(rgba[index + 1] - green), 0, tolerance);
        Assert.InRange(Math.Abs(rgba[index + 2] - blue), 0, tolerance);
    }
}
