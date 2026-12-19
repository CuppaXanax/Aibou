using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Abstractions;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Passes;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;

namespace Aibou.Rendering.Passes;

/// <summary>Composites opt-in screen-space normal-depth outlines after indirect lighting.</summary>
internal sealed class EdgeOutlinePass : IRenderPass, IManagedPipelinePass
{
    public RenderPassScope Scope => RenderPassScope.PerView;

    private RenderGraphResourceId _hdrColor;
    private RenderGraphResourceId _normalDepth;

    /// <summary>The graph pass name.</summary>
    public string Name => "EdgeOutlinePass";

    /// <summary>The lighting stage.</summary>
    public RenderPassStage Stage => RenderPassStage.Lighting;

    /// <summary>Runs after the indirect lighting composite.</summary>
    public int Order => 25;

    /// <summary>Declares the normal-depth input and HDR target.</summary>
    /// <param name="builder">The graph builder.</param>
    public void Setup(RenderGraphBuilder builder)
    {
        _hdrColor = builder.FindTexture("HdrColor");
        _normalDepth = builder.FindTexture("NormalDepth");
        builder.UseTexture(_normalDepth, RhiResourceState.ShaderResource);
        builder.UseTexture(_hdrColor, RhiResourceState.RenderTarget);
    }

    /// <summary>Composites ink when screen-space outlines are enabled.</summary>
    /// <param name="ctx">The graph context.</param>
    public void Execute(RenderGraphContext ctx)
    {
        if (ctx.Renderer.Options.EnableScreenSpaceOutlines || ctx.Scene.ScreenSpaceOutlineStrength > 0.0f)
        {
            ExecuteEdgeOutlines(ctx, ctx.GetTexture(_hdrColor), ctx.GetTexture(_normalDepth));
        }
    }
    private IRhiDevice? _pipelineDevice;
    private RhiPipelineHandle _edgeOutlinePipeline;
    private readonly RhiTextureHandle[] _mrtScratch = new RhiTextureHandle[4];
    private readonly uint[] _rootConstScratch = new uint[40];

    public void Initialize(RendererSubsystem renderer, string? customPostHlsl = null)
    {
        var device = renderer.RhiDevice;
        var compiler = renderer.Compiler ?? throw new InvalidOperationException("A shader compiler is required.");
        _pipelineDevice = device;
        if (_edgeOutlinePipeline.IsValid)
        {
            device.DestroyPipeline(_edgeOutlinePipeline);
        }

        _edgeOutlinePipeline = RhiPipelineHandle.Invalid;
    }

    public void Dispose()
    {
        if (_pipelineDevice is not { } device)
        {
            return;
        }

        if (_edgeOutlinePipeline.IsValid)
        {
            device.DestroyPipeline(_edgeOutlinePipeline);
        }

        _pipelineDevice = null;
    }

    internal void ExecuteEdgeOutlines(RenderGraphContext ctx, RhiTextureHandle hdr, RhiTextureHandle normalDepth)
    {
        if (!_edgeOutlinePipeline.IsValid)
        {
            if (ctx.Renderer.Compiler is null || ctx.Renderer.ShaderLibrary is null ||
                !ctx.Renderer.ShaderLibrary.SourceProvider.TryReadSource("Hlsl/Passes/EdgeOutline.hlsl", out string source))
            {
                throw new InvalidOperationException("The generated EdgeOutline shader is unavailable.");
            }

            var vs = ctx.Renderer.Compiler.Compile(new ShaderCompileRequest("EdgeOutlineVS", BuiltInShaders.SelectSource(ctx.Renderer.RhiDevice, source, global::Aibou.Rendering.Shaders.Passes.EdgeOutlineShader.Wgsl),
                "EdgeOutlineVS", ShaderStage.Vertex));
            var ps = ctx.Renderer.Compiler.Compile(new ShaderCompileRequest("EdgeOutlinePS", BuiltInShaders.SelectSource(ctx.Renderer.RhiDevice, source, global::Aibou.Rendering.Shaders.Passes.EdgeOutlineShader.Wgsl),
                "EdgeOutlinePS", ShaderStage.Pixel));
            _edgeOutlinePipeline = ctx.Renderer.RhiDevice.CreateGraphicsPipeline(new RhiGraphicsPipelineDesc
            {
                VertexShaderBytecode = vs.Bytecode,
                PixelShaderBytecode = ps.Bytecode,
                VertexLayout = [],
                ColorTargetFormats = [RhiFormat.R16G16B16A16_Float],
                DepthMode = RhiDepthMode.Disabled,
                CullMode = RhiCullMode.None,
                BlendMode = RhiBlendMode.AlphaBlend,
                BindingModel = RhiBindingModel.Fullscreen,
                VertexEntryPoint = "EdgeOutlineVS",
                PixelEntryPoint = "EdgeOutlinePS",
                DebugName = "EdgeOutlinePSO"
            });
        }

        var cmd = ctx.CommandList;
        _mrtScratch[0] = hdr;
        cmd.SetRenderTargets(_mrtScratch.AsSpan(0, 1));
        cmd.SetViewport(new RhiViewport(0, 0, ctx.RenderWidth, ctx.RenderHeight));
        cmd.SetScissor(new RhiScissorRect(0, 0, (int)ctx.RenderWidth, (int)ctx.RenderHeight));
        cmd.SetPipeline(_edgeOutlinePipeline);
        cmd.SetConstantBuffer(RootSlots.LightingCb, ctx.Renderer.LightingConstantBuffer, ctx.Renderer.LightingConstantBufferOffset);
        cmd.SetTexture(0, normalDepth);
        float strength = ctx.Scene.ScreenSpaceOutlineStrength > 0.0f
            ? ctx.Scene.ScreenSpaceOutlineStrength : 1.0f;
        var constants = new EdgeOutlineRootConstants
        {
            InkAndStrength = new Vector4(ctx.Scene.ScreenSpaceOutlineColor, strength),
            Parameters = new Vector4(ctx.Renderer.Options.ScreenSpaceNormalThreshold,
                ctx.Renderer.Options.ScreenSpaceDepthThreshold, 1.0f / ctx.RenderWidth, 1.0f / ctx.RenderHeight),
            TextureIndex = ctx.Renderer.RhiDevice.GetBindlessIndex(normalDepth).Index,
            FogParams = new Vector4(ctx.Scene.FogStart, ctx.Scene.FogEnd, 0f, 0f),
            FogColor = new Vector4(ctx.Scene.FogColor, 0f)
        };
        MemoryMarshal.Cast<EdgeOutlineRootConstants, uint>(
            MemoryMarshal.CreateReadOnlySpan(ref constants, 1)).CopyTo(_rootConstScratch);
        cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 20));
        cmd.DrawInstanced(3);
        ctx.Renderer.IncrementDrawCalls();
    }

}
