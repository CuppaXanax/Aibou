using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Passes;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.RHI;

namespace Aibou.Rendering.Passes;

/// <summary>
/// Renders scene geometry into the forward scene targets and, for deferred strategy, three compact material targets consumed by the fullscreen lighting pass. Also draws the physical sky background during <see cref="RenderPassStage.Geometry"/>.
/// </summary>
internal sealed class MainGeometryPass(RendererOptions options, bool enableHdrUav = false) : IRenderPass, IManagedPipelinePass, IAsyncComputeJoinPass
{
    public RenderPassScope Scope => RenderPassScope.PerView;

    private RenderGraphResourceId _hdrColor;
    private RenderGraphResourceId _motionVectors;
    private RenderGraphResourceId _indirectColor;
    private RenderGraphResourceId _normalDepth;
    private RenderGraphResourceId _sceneDepth;
    private RenderGraphResourceId _depthCopy;
    private RenderGraphResourceId _hairShadowMask;
    private RenderGraphResourceId _shadowMap;
    private RenderGraphResourceId _localShadowAtlas;
    private RenderGraphResourceId _iblAtlas;
    private RenderGraphResourceId _giProbesA;
    private RenderGraphResourceId _giProbesB;
    private bool _hasShadow;
    private bool _hasLocalShadow;
    private bool _hasIbl;
    private bool _hasGi;

    private readonly RenderGraphResourceId[] _materialTargets = options.Strategy == RenderStrategy.Deferred
        ? new RenderGraphResourceId[DeferredLightingPass.MaterialTargets.Length] : [];

    public string Name => _materialTargets.Length == 0 ? "MainGeometryPass" : "GBufferPass";
    public RenderPassStage Stage => RenderPassStage.Geometry;
    public int Order => 0;

    public void Setup(RenderGraphBuilder builder)
    {
        uint width = builder.RenderWidth;
        uint height = builder.RenderHeight;
        uint sampleCount = options.MsaaSampleCount;
        string hdrName = sampleCount > 1 ? "HdrColorMsaa" : "HdrColor";
        RHITextureUsage sceneColorUsage = RHITextureUsage.RenderTarget;
        if (sampleCount == 1)
        {
            sceneColorUsage |= RHITextureUsage.ShaderResource;
        }
        RHITextureUsage hdrUsage = sceneColorUsage | RHITextureUsage.CopySrc;
        if (enableHdrUav)
        {
            hdrUsage |= RHITextureUsage.UnorderedAccess;
        }
        _hdrColor = builder.DeclareTransientTexture(hdrName, new RHITextureDesc(
            width, height, RHIFormat.R16G16B16A16_Float, hdrUsage, DebugName: hdrName, SampleCount: sampleCount));
        _motionVectors = builder.DeclareTransientTexture("MotionVectors", new RHITextureDesc(
            width, height, RHIFormat.R16G16_Float, sceneColorUsage, DebugName: "MotionVectors", SampleCount: sampleCount));
        _indirectColor = builder.DeclareTransientTexture("IndirectColor", new RHITextureDesc(
            width, height, RHIFormat.R16G16B16A16_Float, sceneColorUsage, DebugName: "IndirectColor", SampleCount: sampleCount));
        _normalDepth = builder.DeclareTransientTexture("NormalDepth", new RHITextureDesc(
            width, height, RHIFormat.R16G16B16A16_Float, sceneColorUsage, DebugName: "NormalDepth", SampleCount: sampleCount));
        _sceneDepth = options.EnableDepthPrePass ? builder.FindTexture("SceneDepth")
            : builder.DeclareTransientTexture("SceneDepth", new RHITextureDesc(
                width, height, RHIFormat.D24_UNorm_S8_UInt, RHITextureUsage.DepthStencil, DebugName: "SceneDepth", SampleCount: sampleCount));
        _depthCopy = builder.FindTexture("SceneDepthCopy");
        if (_depthCopy.IsValid)
        {
            builder.UseTexture(_depthCopy, RHIResourceState.ShaderResource);
        }

        _hairShadowMask = builder.FindTexture("HairShadowMask");
        if (_hairShadowMask.IsValid)
        {
            builder.UseTexture(_hairShadowMask, RHIResourceState.ShaderResource);
        }

        builder.UseTexture(_hdrColor, RHIResourceState.RenderTarget);
        builder.UseTexture(_motionVectors, RHIResourceState.RenderTarget);
        builder.UseTexture(_indirectColor, RHIResourceState.RenderTarget);
        builder.UseTexture(_normalDepth, RHIResourceState.RenderTarget);
        for (int i = 0; i < _materialTargets.Length; i++)
        {
            string name = DeferredLightingPass.MaterialTargets[i];
            _materialTargets[i] = builder.DeclareTransientTexture(name, new RHITextureDesc(
                width, height, RHIFormat.R16G16B16A16_Float, sceneColorUsage, DebugName: name));
            builder.UseTexture(_materialTargets[i], RHIResourceState.RenderTarget);
        }
        builder.UseTexture(_sceneDepth, RHIResourceState.DepthWrite);

        _hasShadow = true;
        _shadowMap = builder.FindTexture("ShadowMap");
        builder.UseTexture(_shadowMap, RHIResourceState.ShaderResource);

        _localShadowAtlas = builder.FindTexture("LocalShadowAtlas");
        _hasLocalShadow = _localShadowAtlas.IsValid;
        if (_hasLocalShadow)
        {
            builder.UseTexture(_localShadowAtlas, RHIResourceState.ShaderResource);
        }

        _hasIbl = options.EnableSky;
        if (_hasIbl)
        {
            _iblAtlas = builder.FindTexture("IblAtlas");
            builder.UseTexture(_iblAtlas, RHIResourceState.ShaderResource);
        }

        _hasGi = options.EnableProbeGi;
        if (_hasGi)
        {
            _giProbesA = builder.FindTexture(ProbeAtlasNames.A);
            _giProbesB = builder.FindTexture(ProbeAtlasNames.B);
            builder.UseTexture(_giProbesA, RHIResourceState.ShaderResource);
            builder.UseTexture(_giProbesB, RHIResourceState.ShaderResource);
        }
    }

    public void Execute(RenderGraphContext ctx)
    {
        var hdr = ctx.GetTexture(_hdrColor);
        var mv = ctx.GetTexture(_motionVectors);
        var indirect = ctx.GetTexture(_indirectColor);
        var normalDepth = ctx.GetTexture(_normalDepth);
        var depth = ctx.GetTexture(_sceneDepth);
        var shadow = _hasShadow ? ctx.GetTexture(_shadowMap) : RHITextureHandle.Invalid;
        var localShadow = _hasLocalShadow ? ctx.GetTexture(_localShadowAtlas) : RHITextureHandle.Invalid;
        var ibl = _hasIbl ? ctx.GetTexture(_iblAtlas) : RHITextureHandle.Invalid;
        RHITextureHandle bakedLightmap = ctx.Renderer.Draws.EnsureBakedLightmapTexture(ctx.Scene.BakedLightmap);
        var gi = _hasGi
            ? (ctx.Renderer.GiParity == 0 ? ctx.GetTexture(_giProbesA) : ctx.GetTexture(_giProbesB))
            : RHITextureHandle.Invalid;

        uint w = ctx.RenderWidth;
        uint h = ctx.RenderHeight;

        bool deferGpuVisibilityDraws = ctx.Renderer.Draws.ShouldPrepareGpuVisibility;
        if (deferGpuVisibilityDraws)
        {
            ctx.Renderer.Draws.BeginVisibilityPreparation();
            if (ctx.Scene.ViewCount == 0)
            {
                var defaultView = RenderView.FromCamera(in ctx.Scene.Camera);
                ctx.CommandList.SetViewport(new RHIViewport(0, 0, w, h));
                ctx.CommandList.SetScissor(new RHIScissorRect(0, 0, (int)w, (int)h));
                ctx.Renderer.Draws.ExecuteViewDraws(
                    ctx, in defaultView, viewBit: 1u, shadowOnly: false, deferDraws: true);
            }
            else
            {
                for (int v = 0; v < ctx.Scene.ViewCount; v++)
                {
                    ref readonly var view = ref ctx.Scene.Views[v];
                    var vp = view.Viewport.Width > 0f && view.Viewport.Height > 0f
                        ? view.Viewport
                        : new RHIViewport(0, 0, w, h);
                    ctx.CommandList.SetViewport(in vp);
                    ctx.CommandList.SetScissor(new RHIScissorRect(
                        (int)vp.X, (int)vp.Y, (int)(vp.X + vp.Width), (int)(vp.Y + vp.Height)));
                    ctx.Renderer.Draws.ExecuteViewDraws(
                        ctx, in view, viewBit: 1u << v, shadowOnly: false, deferDraws: true);
                }
            }
        }

        ctx.Renderer.Draws.BindMainLightingResources(ctx.CommandList, shadow, ibl, gi,
            ctx.GetTexture(_depthCopy), ctx.GetTexture(_hairShadowMask), localShadowAtlas: localShadow, bakedLightmap: bakedLightmap);
        Span<RHITextureHandle> materialTargets = stackalloc RHITextureHandle[_materialTargets.Length];
        for (int i = 0; i < _materialTargets.Length; i++)
        {
            materialTargets[i] = ctx.GetTexture(_materialTargets[i]);
        }
        ctx.Renderer.Draws.SetMainRenderTargets(ctx.CommandList, hdr, mv, indirect, normalDepth, depth, materialTargets);
        foreach (var target in materialTargets)
        {
            ctx.CommandList.ClearRenderTarget(target, Color4.Transparent);
        }
        ctx.CommandList.ClearRenderTarget(hdr, options.EnableSky ? Color4.Transparent : options.ClearColor ?? Color4.CornflowerBlue);
        ctx.CommandList.ClearRenderTarget(mv, Color4.Transparent);
        ctx.CommandList.ClearRenderTarget(indirect, Color4.Transparent);
        ctx.CommandList.ClearRenderTarget(normalDepth, Color4.Transparent);
        if (!ctx.Scene.PreserveMainDepthStencil && !options.EnableDepthPrePass)
        {
            ctx.CommandList.ClearDepthStencil(depth, 1.0f, 0);
        }

        if (ctx.Scene.ViewCount == 0)
        {
            var defaultView = RenderView.FromCamera(in ctx.Scene.Camera);
            ctx.CommandList.SetViewport(new RHIViewport(0, 0, w, h));
            ctx.CommandList.SetScissor(new RHIScissorRect(0, 0, (int)w, (int)h));
            if (deferGpuVisibilityDraws)
            {
                ctx.Renderer.Draws.ExecuteDeferredVisibilityDraws(ctx, in defaultView, viewBit: 1u);
                ctx.Renderer.Draws.CompleteDeferredVisibilityDraws();
            }
            else
            {
                ctx.Renderer.Draws.ExecuteViewDraws(ctx, in defaultView, viewBit: 1u, shadowOnly: false);
            }
            if (options.EnableSky)
            {
                ExecuteSkyDraw(ctx, hdr, depth, in defaultView, w, h);
            }
            return;
        }

        int viewCount = ctx.Scene.ViewCount;
        for (int v = 0; v < viewCount; v++)
        {
            ref readonly var view = ref ctx.Scene.Views[v];
            var vp = view.Viewport.Width > 0f && view.Viewport.Height > 0f
                ? view.Viewport
                : new RHIViewport(0, 0, w, h);
            var scissor = new RHIScissorRect(
                (int)vp.X,
                (int)vp.Y,
                (int)(vp.X + vp.Width),
                (int)(vp.Y + vp.Height));

            ctx.CommandList.SetViewport(in vp);
            ctx.CommandList.SetScissor(in scissor);
            if (v > 0)
            {
                ctx.Renderer.Draws.SetMainRenderTargets(ctx.CommandList, hdr, mv, indirect, normalDepth, depth, materialTargets);
                if (deferGpuVisibilityDraws)
                {
                    ctx.Renderer.Draws.BindMainLightingResources(ctx.CommandList, shadow, ibl, gi,
                        ctx.GetTexture(_depthCopy), ctx.GetTexture(_hairShadowMask), localShadowAtlas: localShadow, bakedLightmap: bakedLightmap);
                }
                else
                {
                    ctx.Renderer.Draws.BindMainLightingTextures(ctx.CommandList, shadow, ibl, gi,
                        ctx.GetTexture(_depthCopy), ctx.GetTexture(_hairShadowMask), localShadowAtlas: localShadow, bakedLightmap: bakedLightmap);
                }
            }
            if (deferGpuVisibilityDraws)
            {
                ctx.Renderer.Draws.ExecuteDeferredVisibilityDraws(ctx, in view, viewBit: 1u << v);
            }
            else
            {
                ctx.Renderer.Draws.ExecuteViewDraws(ctx, in view, viewBit: 1u << v, shadowOnly: false);
            }
            // The fullscreen sky PSO has no stencil test. In a masked or near-depth
            // overlay it would replace the parent view outside the submitted geometry.
            if (options.EnableSky && vp.MaxDepth >= 1f && (view.Flags & RenderViewFlags.StencilTestEqual) == 0)
            {
                ExecuteSkyDraw(ctx, hdr, depth, in view, (uint)vp.Width, (uint)vp.Height);
            }
        }
        if (deferGpuVisibilityDraws)
        {
            ctx.Renderer.Draws.CompleteDeferredVisibilityDraws();
        }
    }
    private IRHIDevice? _pipelineDevice;
    private RHIPipelineHandle _skyPipeline;
    private readonly RHITextureHandle[] _mrtScratch = new RHITextureHandle[4];
    private readonly uint[] _rootConstScratch = new uint[40];

    public void Initialize(RendererSubsystem renderer)
    {
        var device = renderer.RHIDevice;
        var compiler = renderer.Compiler ?? throw new InvalidOperationException("A shader compiler is required.");
        _pipelineDevice = device;
        var old_skyPipeline = _skyPipeline;
        if (!renderer.Options.EnableSky)
        {
            if (old_skyPipeline.IsValid)
            {
                device.DestroyPipeline(old_skyPipeline);
                _skyPipeline = default;
            }
            return;
        }
        CompiledGraphicsShaderProgram sky = BuiltInShaders.Lighting.CompileGraphicsProgram(
            device, compiler, BuiltInShaders.LightingPrograms.Sky,
            sourceProvider: renderer.ShaderLibrary?.SourceProvider);
        _skyPipeline = device.CreateGraphicsPipeline(new RHIGraphicsPipelineDesc
        {
            VertexShaderBytecode = sky.VertexShader.Bytecode,
            PixelShaderBytecode = sky.PixelShader.Bytecode,
            VertexLayout = [],
            ColorTargetFormats = [RHIFormat.R16G16B16A16_Float],
            DepthTargetFormat = RHIFormat.D24_UNorm_S8_UInt,
            SampleCount = renderer.Options.MsaaSampleCount,
            DepthMode = RHIDepthMode.ReadOnlyLessEqual,
            CullMode = RHICullMode.None,
            BindingModel = RHIBindingModel.Fullscreen,
            VertexEntryPoint = sky.VertexEntryPoint,
            PixelEntryPoint = sky.PixelEntryPoint,
            DebugName = "PhysicalSkyPSO"
        });
        if (old_skyPipeline.IsValid)
        {
            device.DestroyPipeline(old_skyPipeline);
        }
    }

    public void Dispose()
    {
        if (_pipelineDevice is not { } device)
        {
            return;
        }

        if (_skyPipeline.IsValid)
        {
            device.DestroyPipeline(_skyPipeline);
        }

        if (_mainPipeline.IsValid)
        {
            device.DestroyPipeline(_mainPipeline);
        }

        if (_mainStencilPipeline.IsValid)
        {
            device.DestroyPipeline(_mainStencilPipeline);
        }

        _pipelineDevice = null;
    }

    internal void ExecuteSkyDraw(RenderGraphContext ctx, RHITextureHandle hdrColor, RHITextureHandle depth, in RenderView view, uint width, uint height)
    {
        var environmentPixels = ctx.Renderer.HdrEnvironmentGpu;
        var cmd = ctx.CommandList;
        _mrtScratch[0] = hdrColor;
        cmd.SetRenderTargets(_mrtScratch.AsSpan(0, 1), depth);
        cmd.SetPipeline(_skyPipeline);
        cmd.SetConstantBuffer(RootSlots.LightingCb, ctx.Renderer.LightingConstantBuffer, ctx.Renderer.LightingConstantBufferOffset);

        // Reconstruct unjittered view-projection for crisp sky rays
        Matrix4x4 vp = view.ViewProj;
        Matrix4x4.Invert(vp, out Matrix4x4 invVp);

        var sun = ctx.Scene.SunLight;
        Vector3 skySunColor = sun.PhotometryMode == LightPhotometryMode.Physical
            ? Vector3.Zero
            : sun.Color * sun.Intensity;
        var rc = new SkyRootConstants
        {
            InvViewProj = invVp,
            Flags = 0u,
            SunColorR = skySunColor.X,
            SunColorG = skySunColor.Y,
            SunColorB = skySunColor.Z,
            EnvironmentBufferIndex = environmentPixels.BufferIndex,
            EnvironmentWidth = environmentPixels.Width,
            EnvironmentHeight = environmentPixels.Height,
            EnvironmentRotation = ctx.Scene.EnvironmentRotationRadians,
            EnvironmentScale = ctx.Scene.EnvironmentScale
        };
        MemoryMarshal.Cast<SkyRootConstants, uint>(MemoryMarshal.CreateReadOnlySpan(ref rc, 1)).CopyTo(_rootConstScratch);
        cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 28));
        cmd.DrawInstanced(3);
        ctx.Renderer.IncrementDrawCalls();
    }

    private RHIPipelineHandle _mainPipeline;
    internal RHIPipelineHandle MainPipeline => _mainPipeline;
    private RHIPipelineHandle _mainStencilPipeline;
    internal RHIPipelineHandle MainStencilPipeline => _mainStencilPipeline;

    internal void InitializeMainOverride(RendererSubsystem renderer, RendererSubsystem.MainOverride? source)
    {
        var device = renderer.RHIDevice;
        if (source is null)
        {
            if (_mainPipeline.IsValid)
            {
                device.DestroyPipeline(_mainPipeline);
            }

            _mainPipeline = RHIPipelineHandle.Invalid;
            if (_mainStencilPipeline.IsValid)
            {
                device.DestroyPipeline(_mainStencilPipeline);
            }

            _mainStencilPipeline = RHIPipelineHandle.Invalid;
            return;
        }
        var vertexLayout = ScenePipelineVertexLayout.Create();
        var mainVs = source.MainVS;
        var mainPs = source.MainPS;
        RHIFormat[] mainFormats =
        [
            RHIFormat.R16G16B16A16_Float,
            RHIFormat.R16G16_Float,
            RHIFormat.R16G16B16A16_Float,
            RHIFormat.R16G16B16A16_Float
        ];
        var old__mainPipeline = _mainPipeline;
        var old__mainStencilPipeline = _mainStencilPipeline;
        _mainPipeline = device.CreateGraphicsPipeline(new RHIGraphicsPipelineDesc
        {
            VertexShaderBytecode = mainVs.Bytecode,
            PixelShaderBytecode = mainPs.Bytecode,
            VertexLayout = vertexLayout,
            VertexStrideBytes = (uint)Unsafe.SizeOf<AibouVertex>(),
            ColorTargetFormats = mainFormats,
            DepthTargetFormat = RHIFormat.D24_UNorm_S8_UInt,
            SampleCount = renderer.Options.MsaaSampleCount,
            CullMode = RHICullMode.None,
            DepthMode = RHIDepthMode.ReadWriteLessEqual,
            Stencil = RHIStencilDesc.Disabled,
            BindingModel = RHIBindingModel.Main,
            VertexEntryPoint = "MainVS",
            PixelEntryPoint = "MainPS",
            DebugName = "MainPbrMToonPSO"
        });
        _mainStencilPipeline = device.CreateGraphicsPipeline(new RHIGraphicsPipelineDesc
        {
            VertexShaderBytecode = mainVs.Bytecode,
            PixelShaderBytecode = mainPs.Bytecode,
            VertexLayout = vertexLayout,
            VertexStrideBytes = (uint)Unsafe.SizeOf<AibouVertex>(),
            ColorTargetFormats = mainFormats,
            DepthTargetFormat = RHIFormat.D24_UNorm_S8_UInt,
            SampleCount = renderer.Options.MsaaSampleCount,
            CullMode = RHICullMode.None,
            DepthMode = RHIDepthMode.ReadWriteLessEqual,
            Stencil = new RHIStencilDesc
            {
                Enabled = true,
                ReadMask = 0xFF,
                WriteMask = 0x00,
                Compare = RHICompareFunc.Equal,
                PassOp = RHIStencilOp.Keep,
                FailOp = RHIStencilOp.Keep,
                DepthFailOp = RHIStencilOp.Keep
            },
            BindingModel = RHIBindingModel.Main,
            VertexEntryPoint = "MainVS",
            PixelEntryPoint = "MainPS",
            DebugName = "MainPbrMToonStencilPSO"
        });
        if (old__mainPipeline.IsValid)
        {
            device.DestroyPipeline(old__mainPipeline);
        }

        if (old__mainStencilPipeline.IsValid)
        {
            device.DestroyPipeline(old__mainStencilPipeline);
        }
    }
}
