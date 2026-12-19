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

/// <summary>
/// Composites ambient-occluded indirect lighting additively onto the HDR color buffer, or renders diagnostic lighting debug views.
/// </summary>
internal sealed class IndirectCompositePass(RendererOptions options) : IRenderPass, IManagedPipelinePass
{
    public RenderPassScope Scope => RenderPassScope.PerView;

    private RenderGraphResourceId _hdrColor;
    private RenderGraphResourceId _indirectColor;
    private RenderGraphResourceId _normalDepth;
    private RenderGraphResourceId _aoFinal;
    private bool _hasAo;

    public string Name => "IndirectCompositePass";
    public RenderPassStage Stage => RenderPassStage.Lighting;
    public int Order => 20;

    public void Setup(RenderGraphBuilder builder)
    {
        _hdrColor = builder.FindTexture("HdrColor");
        _indirectColor = builder.FindTexture("IndirectColor");
        _normalDepth = builder.FindTexture("NormalDepth");
        _hasAo = options.EnableSsao;

        builder.UseTexture(_indirectColor, RhiResourceState.ShaderResource);
        builder.UseTexture(_normalDepth, RhiResourceState.ShaderResource);
        if (_hasAo)
        {
            _aoFinal = builder.FindTexture("AoFinal");
            builder.UseTexture(_aoFinal, RhiResourceState.ShaderResource);
        }

        builder.UseTexture(_hdrColor, RhiResourceState.RenderTarget);
    }

    public void Execute(RenderGraphContext ctx)
    {
        var hdr = ctx.GetTexture(_hdrColor);
        var indirect = ctx.GetTexture(_indirectColor);
        var normalDepth = ctx.GetTexture(_normalDepth);
        var aoFinal = _hasAo ? ctx.GetTexture(_aoFinal) : RhiTextureHandle.Invalid;
        ExecuteIndirectComposite(ctx, hdr, indirect, normalDepth, aoFinal);
    }
    private IRhiDevice? _pipelineDevice;
    private RhiPipelineHandle _compositeAddPipeline;
    private RhiPipelineHandle _compositeDebugPipeline;
    private readonly RhiTextureHandle[] _mrtScratch = new RhiTextureHandle[4];
    private readonly uint[] _rootConstScratch = new uint[40];

    public void Initialize(RendererSubsystem renderer, string? customPostHlsl = null)
    {
        var device = renderer.RhiDevice;
        var compiler = renderer.Compiler ?? throw new InvalidOperationException("A shader compiler is required.");
        _pipelineDevice = device;
        var old_compositeAddPipeline = _compositeAddPipeline;
        var old_compositeDebugPipeline = _compositeDebugPipeline;
        string lightingSrc = renderer.ShaderLibrary is not null &&
            renderer.ShaderLibrary.SourceProvider.TryReadSource(BuiltInShaders.LightingHlslPath, out string resolvedLighting)
                ? resolvedLighting : BuiltInShaders.LightingHlsl;
        var lightingVs = compiler.Compile(new ShaderCompileRequest("AibouLightingVS", BuiltInShaders.SelectSource(device, lightingSrc, BuiltInShaders.LightingWgsl), "LightingVS", ShaderStage.Vertex));
        var compositePs = compiler.Compile(new ShaderCompileRequest("AibouCompositePS", BuiltInShaders.SelectSource(device, lightingSrc, BuiltInShaders.LightingWgsl), "CompositePS", ShaderStage.Pixel));
        _compositeAddPipeline = device.CreateGraphicsPipeline(new RhiGraphicsPipelineDesc
        {
            VertexShaderBytecode = lightingVs.Bytecode,
            PixelShaderBytecode = compositePs.Bytecode,
            VertexLayout = [],
            ColorTargetFormats = [RhiFormat.R16G16B16A16_Float],
            DepthMode = RhiDepthMode.Disabled,
            CullMode = RhiCullMode.None,
            BlendMode = RhiBlendMode.Additive,
            BindingModel = RhiBindingModel.Fullscreen,
            VertexEntryPoint = "LightingVS",
            PixelEntryPoint = "CompositePS",
            DebugName = "IndirectCompositeAddPSO"
        });
        _compositeDebugPipeline = device.CreateGraphicsPipeline(new RhiGraphicsPipelineDesc
        {
            VertexShaderBytecode = lightingVs.Bytecode,
            PixelShaderBytecode = compositePs.Bytecode,
            VertexLayout = [],
            ColorTargetFormats = [RhiFormat.R16G16B16A16_Float],
            DepthMode = RhiDepthMode.Disabled,
            CullMode = RhiCullMode.None,
            BlendMode = RhiBlendMode.Opaque,
            BindingModel = RhiBindingModel.Fullscreen,
            VertexEntryPoint = "LightingVS",
            PixelEntryPoint = "CompositePS",
            DebugName = "IndirectCompositeDebugPSO"
        });
        if (old_compositeAddPipeline.IsValid)
        {
            device.DestroyPipeline(old_compositeAddPipeline);
        }

        if (old_compositeDebugPipeline.IsValid)
        {
            device.DestroyPipeline(old_compositeDebugPipeline);
        }
    }

    public void Dispose()
    {
        if (_pipelineDevice is not { } device)
        {
            return;
        }

        if (_compositeAddPipeline.IsValid)
        {
            device.DestroyPipeline(_compositeAddPipeline);
        }

        if (_compositeDebugPipeline.IsValid)
        {
            device.DestroyPipeline(_compositeDebugPipeline);
        }

        _pipelineDevice = null;
    }

    internal void ExecuteIndirectComposite(
        RenderGraphContext ctx,
        RhiTextureHandle hdrColor,
        RhiTextureHandle indirectColor,
        RhiTextureHandle normalDepth,
        RhiTextureHandle aoFinal)
    {
        uint w = ctx.RenderWidth;
        uint h = ctx.RenderHeight;
        uint halfW = System.Math.Max(1u, w / 2u);
        uint halfH = System.Math.Max(1u, h / 2u);

        var cmd = ctx.CommandList;
        _mrtScratch[0] = hdrColor;
        cmd.SetRenderTargets(_mrtScratch.AsSpan(0, 1));
        cmd.SetViewport(new RhiViewport(0, 0, w, h));
        cmd.SetScissor(new RhiScissorRect(0, 0, (int)w, (int)h));

        bool isDebug = ctx.Renderer.Options.DebugView != LightingDebugView.None;
        cmd.SetPipeline(isDebug ? _compositeDebugPipeline : _compositeAddPipeline);
        cmd.SetConstantBuffer(RootSlots.LightingCb, ctx.Renderer.LightingConstantBuffer, ctx.Renderer.LightingConstantBufferOffset);
        cmd.SetTexture(0, indirectColor);
        if (aoFinal.IsValid)
        {
            cmd.SetTexture(1, aoFinal);
        }

        cmd.SetTexture(2, normalDepth);

        var rc = new CompositeRootConstants
        {
            IndirectIdx = ctx.Renderer.RhiDevice.GetBindlessIndex(indirectColor).Index,
            AoFinalIdx = aoFinal.IsValid ? ctx.Renderer.RhiDevice.GetBindlessIndex(aoFinal).Index : uint.MaxValue,
            NormalDepthIdx = ctx.Renderer.RhiDevice.GetBindlessIndex(normalDepth).Index,
            DebugView = (uint)ctx.Renderer.Options.DebugView,
            InvFullRes = new Vector2(1.0f / w, 1.0f / h),
            InvHalfRes = new Vector2(1.0f / halfW, 1.0f / halfH),
            Flags = aoFinal.IsValid ? 1u : 0u,
            AoIntensity = 1.0f
        };
        MemoryMarshal.Cast<CompositeRootConstants, uint>(MemoryMarshal.CreateReadOnlySpan(ref rc, 1)).CopyTo(_rootConstScratch);
        cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 12));
        cmd.DrawInstanced(3);
        ctx.Renderer.IncrementDrawCalls();
    }

}
