using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Abstractions;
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
using Aibou.Rhi;

namespace Aibou.Rendering.Passes;

/// <summary>Filters the display-encoded LDR target after HDR effects are applied once.</summary>
internal sealed class FxaaPass(RendererOptions options, RhiFormat outputFormat) : IRenderPass, IManagedPipelinePass
{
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
            ? builder.DeclareTransientTexture("PostTarget", new RhiTextureDesc(builder.PostWidth,
                builder.PostHeight, outputFormat, RhiTextureUsage.RenderTarget | RhiTextureUsage.ShaderResource,
                DebugName: "PostTarget"))
            : builder.FindTexture("BackBuffer");
        builder.UseTexture(_source, RhiResourceState.ShaderResource);
        builder.UseTexture(_target, RhiResourceState.RenderTarget);
    }

    /// <inheritdoc />
    public void Execute(RenderGraphContext ctx)
    {
        if (options.UseFxaaPass)
        {
            ExecuteFxaa(ctx, ctx.GetTexture(_source), ctx.GetTexture(_target));
        }
    }
    private IRhiDevice? _pipelineDevice;
    private RhiPipelineHandle _fxaaPipeline;
    private readonly RhiTextureHandle[] _mrtScratch = new RhiTextureHandle[4];
    private readonly uint[] _rootConstScratch = new uint[40];

    public void Initialize(RendererSubsystem renderer, string? customPostHlsl = null)
    {
        var device = renderer.RhiDevice;
        var compiler = renderer.Compiler ?? throw new InvalidOperationException("A shader compiler is required.");
        _pipelineDevice = device;
        var old_fxaaPipeline = _fxaaPipeline;
        string fxaaSource = renderer.ShaderLibrary!.SourceProvider.TryReadSource("Hlsl/Passes/Fxaa.hlsl", out string fxaaHlsl)
            ? fxaaHlsl : throw new InvalidOperationException("The generated FXAA shader is missing.");
        var fxaaVs = compiler.Compile(new ShaderCompileRequest("AibouFxaaVS", BuiltInShaders.SelectSource(device, fxaaSource, global::Aibou.Rendering.Shaders.BuiltIn.FxaaShader.Wgsl), "FxaaVS", ShaderStage.Vertex));
        var fxaaPs = compiler.Compile(new ShaderCompileRequest("AibouFxaaPS", BuiltInShaders.SelectSource(device, fxaaSource, global::Aibou.Rendering.Shaders.BuiltIn.FxaaShader.Wgsl), "FxaaPS", ShaderStage.Pixel));
        _fxaaPipeline = device.CreateGraphicsPipeline(new RhiGraphicsPipelineDesc
        {
            VertexShaderBytecode = fxaaVs.Bytecode,
            PixelShaderBytecode = fxaaPs.Bytecode,
            VertexLayout = [],
            ColorTargetFormats = [device.BackBufferFormat],
            DepthMode = RhiDepthMode.Disabled,
            CullMode = RhiCullMode.None,
            BindingModel = RhiBindingModel.Post,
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

    internal void ExecuteFxaa(RenderGraphContext ctx, RhiTextureHandle ldr, RhiTextureHandle output)
    {
        var cmd = ctx.CommandList;
        _mrtScratch[0] = output;
        cmd.SetRenderTargets(_mrtScratch.AsSpan(0, 1));
        cmd.SetViewport(new RhiViewport(0, 0, ctx.PostWidth, ctx.PostHeight));
        cmd.SetScissor(new RhiScissorRect(0, 0, (int)ctx.PostWidth, (int)ctx.PostHeight));
        cmd.SetPipeline(_fxaaPipeline);
        cmd.SetTexture(0, ldr);
        var constants = new FxaaRootConstants
        {
            LdrTextureIndex = ctx.Renderer.RhiDevice.GetBindlessIndex(ldr).Index,
            Enabled = ctx.Renderer.Options.DebugView == LightingDebugView.None && ctx.Scene.RetroDitherLevels <= 0f
                && ctx.Scene.OutputEncoding == OutputEncoding.Srgb ? 1u : 0u
        };
        MemoryMarshal.Cast<FxaaRootConstants, uint>(MemoryMarshal.CreateReadOnlySpan(ref constants, 1))
            .CopyTo(_rootConstScratch);
        cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 4));
        cmd.DrawInstanced(3);
        ctx.Renderer.IncrementDrawCalls();
    }

}
