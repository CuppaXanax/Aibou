using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Rendering.Lighting;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Passes;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.RHI;

namespace Aibou.Rendering.Passes;

/// <summary>Filters the display-encoded LDR target after HDR effects are applied once.</summary>
internal sealed class FxaaPass(RendererOptions options, RHIFormat outputFormat) : IRenderPass, IManagedPipelinePass
{
    private RHIDisplayOutputMode _actualOutputMode = RHIDisplayOutputMode.SdrSrgb;
    public RenderPassScope Scope => RenderPassScope.PerView;

    private RenderGraphResourceId _source;
    private RenderGraphResourceId _target;

    /// <inheritdoc />
    public string Name => "FxaaPass";
    /// <inheritdoc />
    public RenderPassStage Stage => RenderPassStage.PostProcess;
    /// <inheritdoc />
    public int Order => 1;

    /// <inheritdoc />
    public void Setup(RenderGraphBuilder builder)
    {
        // The pass remains in the recipe when FXAA is toggled off between frames.
        if (!options.UseFxaaPass)
        {
            return;
        }

        _source = builder.FindTexture("CustomPostAfterTonemapping");
        if (!_source.IsValid)
        {
            _source = builder.FindTexture("LdrTarget");
        }

        bool usePostTarget = options.UseInternalResolution && !options.UseTemporalUpscaling;
        _target = usePostTarget
            ? builder.DeclareTransientTexture("PostTarget", new RHITextureDesc(builder.PostWidth,
                builder.PostHeight, outputFormat, RHITextureUsage.RenderTarget | RHITextureUsage.ShaderResource,
                DebugName: "PostTarget"))
            : builder.FindTexture("BackBuffer");
        builder.UseTexture(_source, RHIResourceState.ShaderResource);
        builder.UseTexture(_target, RHIResourceState.RenderTarget);
    }

    /// <inheritdoc />
    public void Execute(RenderGraphContext ctx)
    {
        if (options.UseFxaaPass)
        {
            ExecuteFxaa(ctx, ctx.GetTexture(_source), ctx.GetTexture(_target));
        }
    }
    private IRHIDevice? _pipelineDevice;
    private RHIPipelineHandle _fxaaPipeline;
    private readonly RHITextureHandle[] _mrtScratch = new RHITextureHandle[4];
    private readonly uint[] _rootConstScratch = new uint[40];

    public void Initialize(RendererSubsystem renderer)
    {
        var device = renderer.RHIDevice;
        _actualOutputMode = device.ActualDisplayOutputMode;
        var compiler = renderer.Compiler ?? throw new InvalidOperationException("A shader compiler is required.");
        _pipelineDevice = device;
        var old_fxaaPipeline = _fxaaPipeline;
        var (fxaaVs, fxaaPs) = RendererBuiltInShaderRequests.CompileEffect(
            RendererPassPlan.RendererPassFlags.Fxaa, device.ShaderTarget, compiler, renderer.ShaderLibrary?.SourceProvider);
        _fxaaPipeline = device.CreateGraphicsPipeline(new RHIGraphicsPipelineDesc
        {
            VertexShaderBytecode = fxaaVs.Bytecode,
            PixelShaderBytecode = fxaaPs.Bytecode,
            VertexLayout = [],
            ColorTargetFormats = [device.BackBufferFormat],
            DepthMode = RHIDepthMode.Disabled,
            CullMode = RHICullMode.None,
            BindingModel = RHIBindingModel.Post,
            VertexEntryPoint = "FxaaVS",
            PixelEntryPoint = "FxaaPS",
            DebugName = "LdrFxaaPSO"
        });
        if (old_fxaaPipeline.IsValid)
        {
            device.DestroyPipeline(old_fxaaPipeline);
        }
    }

    public void Dispose()
    {
        if (_pipelineDevice is not { } device)
        {
            return;
        }

        if (_fxaaPipeline.IsValid)
        {
            device.DestroyPipeline(_fxaaPipeline);
        }

        _pipelineDevice = null;
    }

    internal void ExecuteFxaa(RenderGraphContext ctx, RHITextureHandle ldr, RHITextureHandle output)
    {
        var cmd = ctx.CommandList;
        _mrtScratch[0] = output;
        cmd.SetRenderTargets(_mrtScratch.AsSpan(0, 1));
        cmd.SetViewport(new RHIViewport(0, 0, ctx.PostWidth, ctx.PostHeight));
        cmd.SetScissor(new RHIScissorRect(0, 0, (int)ctx.PostWidth, (int)ctx.PostHeight));
        cmd.SetPipeline(_fxaaPipeline);
        cmd.SetTexture(0, ldr);
        var constants = new FxaaRootConstants
        {
            LdrTextureIndex = ctx.Renderer.RHIDevice.GetBindlessIndex(ldr).Index,
            Enabled = ctx.Renderer.Options.DebugView == LightingDebugView.None && ctx.Scene.RetroDitherLevels <= 0f
                && ctx.Scene.OutputEncoding == OutputEncoding.Srgb
                && _actualOutputMode == RHIDisplayOutputMode.SdrSrgb ? 1u : 0u
        };
        MemoryMarshal.Cast<FxaaRootConstants, uint>(MemoryMarshal.CreateReadOnlySpan(ref constants, 1))
            .CopyTo(_rootConstScratch);
        cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 4));
        cmd.DrawInstanced(3);
        ctx.Renderer.IncrementDrawCalls();
    }

}
