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
using Aibou.Rendering.PostProcess;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.RHI;

namespace Aibou.Rendering.Passes;

/// <summary>Builds an opt-in five-level HDR bloom pyramid before tone mapping.</summary>
internal sealed class BloomPass : IRenderPass, IManagedPipelinePass
{
    public RenderPassScope Scope => RenderPassScope.PerView;

    private const int Levels = 5;
    private static readonly string[] LevelNames = ["BloomTexture", "BloomMip1", "BloomMip2", "BloomMip3", "BloomMip4"];
    private readonly RenderGraphResourceId[] _levels = new RenderGraphResourceId[Levels];
    private readonly uint[] _widths = new uint[Levels];
    private readonly uint[] _heights = new uint[Levels];
    private readonly PostProcessProfile _sceneBaseProfile = new("Scene Bloom");
    private readonly PostProcessProfile _viewProfileScratch = new("View Bloom");
    private RenderGraphResourceId _source;

    /// <summary>The graph pass name.</summary>
    public string Name => "BloomPass";
    /// <summary>The post-process stage.</summary>
    public RenderPassStage Stage => RenderPassStage.PostProcess;
    /// <summary>Executes before the retro and tone-mapping passes.</summary>
    public int Order => -20;

    /// <summary>Declares the HDR input and five transient pyramid textures.</summary>
    public void Setup(RenderGraphBuilder builder)
    {
        _source = PostProcessPass.FindHdrColor(builder, includeRetro: false);
        builder.UseTexture(_source, RHIResourceState.ShaderResource);
        for (int i = 0; i < Levels; i++)
        {
            _widths[i] = System.Math.Max(1u, builder.PostWidth >> (i + 1));
            _heights[i] = System.Math.Max(1u, builder.PostHeight >> (i + 1));
            _levels[i] = builder.DeclareTransientTexture(LevelNames[i],
                new RHITextureDesc(_widths[i], _heights[i], RHIFormat.R16G16B16A16_Float,
                    RHITextureUsage.RenderTarget | RHITextureUsage.ShaderResource,
                    DebugName: LevelNames[i]));
            builder.UseTexture(_levels[i], RHIResourceState.ShaderResource);
        }
    }

    /// <summary>Downsamples with first-level Karis weights, then upsamples additively through the pyramid.</summary>
    public void Execute(RenderGraphContext ctx)
    {
        RHITextureHandle source = ctx.GetTexture(_source);
        float threshold = ResolveViewProfile(ctx)?.BloomThreshold ?? ctx.Scene.BloomThreshold;
        for (int i = 0; i < Levels; i++)
        {
            ExecuteBloom(ctx, source, ctx.GetTexture(_levels[i]),
                _widths[i], _heights[i], i == 0 ? threshold : 0f, false, i == 0);
            source = ctx.GetTexture(_levels[i]);
        }
        for (int i = Levels - 1; i > 0; i--)
        {
            ExecuteBloom(ctx, ctx.GetTexture(_levels[i]), ctx.GetTexture(_levels[i - 1]),
                _widths[i - 1], _heights[i - 1], 0f, true);
        }
    }

    private PostProcessProfile? ResolveViewProfile(RenderGraphContext ctx)
    {
        int overrideIndex = ctx.ViewIndex + 1;
        PostProcessCameraOverride? cameraOverride = overrideIndex >= 0 &&
            overrideIndex < ctx.Scene.PostProcessCameraOverrides.Length
                ? ctx.Scene.PostProcessCameraOverrides[overrideIndex]
                : null;
        bool hasCameraOverride = cameraOverride is { Enabled: true, Profile: not null } &&
            float.IsFinite(cameraOverride.Weight) && cameraOverride.Weight > 0f;
        PostProcessProfile? configuredBase = ctx.Scene.PostProcessProfile;
        if (configuredBase is null && ctx.Scene.PostProcessVolumes.Count == 0 && !hasCameraOverride)
        {
            return null;
        }

        PostProcessProfile baseProfile = configuredBase ?? _sceneBaseProfile;
        if (configuredBase is null)
        {
            baseProfile.Exposure = ctx.Scene.Exposure;
            baseProfile.Tonemap = ctx.Scene.Tonemap;
            baseProfile.TonemapSettings = ctx.Scene.TonemapSettings;
            baseProfile.BloomIntensity = ctx.Scene.BloomIntensity;
            baseProfile.BloomThreshold = ctx.Scene.BloomThreshold;
            baseProfile.VignetteIntensity = ctx.Scene.VignetteStrength;
            baseProfile.FilmGrainIntensity = ctx.Scene.FilmGrainIntensity;
            baseProfile.ChromaticAberration = ctx.Scene.ChromaticAberration;
            baseProfile.LensDistortion = ctx.Scene.LensDistortion;
            baseProfile.LensFlareIntensity = ctx.Scene.LensFlareIntensity;
            baseProfile.LensDirtIntensity = ctx.Scene.LensDirtIntensity;
        }

        Vector3 cameraPosition = ctx.ViewIndex >= 0 && ctx.ViewIndex < ctx.Scene.Views.Length
            ? ctx.Scene.Views[ctx.ViewIndex].Position
            : ctx.Scene.Camera.Position;
        PostProcessVolumeBlender.Evaluate(cameraPosition,
            CollectionsMarshal.AsSpan(ctx.Scene.PostProcessVolumes), baseProfile, _viewProfileScratch);
        if (hasCameraOverride)
        {
            cameraOverride!.Profile!.BlendInto(_viewProfileScratch, cameraOverride.Profile,
                Math.Clamp(cameraOverride.Weight, 0f, 1f));
        }

        return _viewProfileScratch;
    }

    private IRHIDevice? _pipelineDevice;
    private RHIPipelineHandle _bloomDownPipeline;
    private RHIPipelineHandle _bloomUpPipeline;
    private readonly RHITextureHandle[] _mrtScratch = new RHITextureHandle[4];
    private readonly uint[] _rootConstScratch = new uint[40];

    public void Initialize(RendererSubsystem renderer)
    {
        var device = renderer.RHIDevice;
        var compiler = renderer.Compiler ?? throw new InvalidOperationException("A shader compiler is required.");
        _pipelineDevice = device;
        var old_bloomDownPipeline = _bloomDownPipeline;
        var old_bloomUpPipeline = _bloomUpPipeline;
        var (bloomVs, bloomPs) = RendererBuiltInShaderRequests.CompileEffect(
            RendererPassPlan.RendererPassFlags.Bloom, device.ShaderTarget, compiler, renderer.ShaderLibrary?.SourceProvider);
        var bloomDesc = new RHIGraphicsPipelineDesc
        {
            VertexShaderBytecode = bloomVs.Bytecode,
            PixelShaderBytecode = bloomPs.Bytecode,
            VertexLayout = [],
            ColorTargetFormats = [RHIFormat.R16G16B16A16_Float],
            DepthMode = RHIDepthMode.Disabled,
            CullMode = RHICullMode.None,
            BindingModel = RHIBindingModel.Post,
            VertexEntryPoint = "BloomVS",
            PixelEntryPoint = "BloomPS",
            DebugName = "BloomDownsamplePSO"
        };
        _bloomDownPipeline = device.CreateGraphicsPipeline(bloomDesc);
        _bloomUpPipeline = device.CreateGraphicsPipeline(bloomDesc with
        {
            BlendMode = RHIBlendMode.Additive,
            DebugName = "BloomUpsamplePSO"
        });
        if (old_bloomDownPipeline.IsValid)
        {
            device.DestroyPipeline(old_bloomDownPipeline);
        }

        if (old_bloomUpPipeline.IsValid)
        {
            device.DestroyPipeline(old_bloomUpPipeline);
        }
    }

    public void Dispose()
    {
        if (_pipelineDevice is not { } device)
        {
            return;
        }

        if (_bloomDownPipeline.IsValid)
        {
            device.DestroyPipeline(_bloomDownPipeline);
        }

        if (_bloomUpPipeline.IsValid)
        {
            device.DestroyPipeline(_bloomUpPipeline);
        }

        _pipelineDevice = null;
    }

    internal void ExecuteBloom(RenderGraphContext ctx, RHITextureHandle source, RHITextureHandle target,
        uint width, uint height, float threshold, bool upsample, bool firstDownsample = false)
    {
        var cmd = ctx.CommandList;
        Span<RHIResourceBarrier> barrier = stackalloc RHIResourceBarrier[1];
        barrier[0] = RHIResourceBarrier.Transition(target, RHIResourceState.ShaderResource, RHIResourceState.RenderTarget);
        cmd.ResourceBarrier(barrier);
        _mrtScratch[0] = target;
        cmd.SetRenderTargets(_mrtScratch.AsSpan(0, 1));
        cmd.SetViewport(new RHIViewport(0, 0, width, height));
        cmd.SetScissor(new RHIScissorRect(0, 0, (int)width, (int)height));
        cmd.SetPipeline(upsample ? _bloomUpPipeline : _bloomDownPipeline);
        cmd.SetTexture(0, source);
        var rc = new BloomRootConstants
        {
            SourceTextureIndex = ctx.Renderer.RHIDevice.GetBindlessIndex(source).Index,
            Threshold = threshold,
            Mode = upsample ? 1u : firstDownsample ? 0u : 2u,
            SoftKnee = ctx.Scene.BloomSoftKnee
        };
        MemoryMarshal.Cast<BloomRootConstants, uint>(MemoryMarshal.CreateReadOnlySpan(ref rc, 1))
            .CopyTo(_rootConstScratch);
        cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 4));
        cmd.DrawInstanced(3);
        barrier[0] = RHIResourceBarrier.Transition(target, RHIResourceState.RenderTarget, RHIResourceState.ShaderResource);
        cmd.ResourceBarrier(barrier);
        ctx.Renderer.IncrementDrawCalls();
    }

}
