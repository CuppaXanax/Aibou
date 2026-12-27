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
/// Applies a half-resolution depth-aware 5x5 bilateral filter to the raw ambient occlusion buffer.
/// </summary>
internal sealed class AoBlurPass : IRenderPass, IManagedPipelinePass
{
    public RenderPassScope Scope => RenderPassScope.PerView;

    private RenderGraphResourceId _aoRaw;
    private RenderGraphResourceId _aoFinal;

    public string Name => "AoBlurPass";
    public RenderPassStage Stage => RenderPassStage.Lighting;
    public int Order => 10;

    public void Setup(RenderGraphBuilder builder)
    {
        uint halfW = System.Math.Max(1u, builder.RenderWidth / 2u);
        uint halfH = System.Math.Max(1u, builder.RenderHeight / 2u);
        _aoRaw = builder.FindTexture("AoRaw");
        _aoFinal = builder.DeclareTransientTexture("AoFinal", new RHITextureDesc(
            halfW, halfH, RHIFormat.R16G16_Float, RHITextureUsage.RenderTarget | RHITextureUsage.ShaderResource, DebugName: "AoFinal"));

        builder.UseTexture(_aoRaw, RHIResourceState.ShaderResource);
        builder.UseTexture(_aoFinal, RHIResourceState.RenderTarget);
    }

    public void Execute(RenderGraphContext ctx)
    {
        ExecuteAoBlur(ctx, ctx.GetTexture(_aoRaw), ctx.GetTexture(_aoFinal));
    }
    private IRHIDevice? _pipelineDevice;
    private RHIPipelineHandle _aoBlurPipeline;
    private readonly RHITextureHandle[] _mrtScratch = new RHITextureHandle[4];
    private readonly uint[] _rootConstScratch = new uint[40];

    public void Initialize(RendererSubsystem renderer)
    {
        var device = renderer.RHIDevice;
        var compiler = renderer.Compiler ?? throw new InvalidOperationException("A shader compiler is required.");
        _pipelineDevice = device;
        var old_aoBlurPipeline = _aoBlurPipeline;
        CompiledGraphicsShaderProgram aoBlur = BuiltInShaders.Lighting.CompileGraphicsProgram(
            device, compiler, BuiltInShaders.LightingPrograms.AoBlur,
            sourceProvider: renderer.ShaderLibrary?.SourceProvider);
        _aoBlurPipeline = device.CreateGraphicsPipeline(new RHIGraphicsPipelineDesc
        {
            VertexShaderBytecode = aoBlur.VertexShader.Bytecode,
            PixelShaderBytecode = aoBlur.PixelShader.Bytecode,
            VertexLayout = [],
            ColorTargetFormats = [RHIFormat.R16G16_Float],
            DepthMode = RHIDepthMode.Disabled,
            CullMode = RHICullMode.None,
            BindingModel = RHIBindingModel.Fullscreen,
            VertexEntryPoint = aoBlur.VertexEntryPoint,
            PixelEntryPoint = aoBlur.PixelEntryPoint,
            DebugName = "AoBlurPSO"
        });
        if (old_aoBlurPipeline.IsValid)
        {
            device.DestroyPipeline(old_aoBlurPipeline);
        }
    }

    public void Dispose()
    {
        if (_pipelineDevice is not { } device)
        {
            return;
        }

        if (_aoBlurPipeline.IsValid)
        {
            device.DestroyPipeline(_aoBlurPipeline);
        }

        _pipelineDevice = null;
    }

    internal void ExecuteAoBlur(RenderGraphContext ctx, RHITextureHandle aoRaw, RHITextureHandle aoFinal)
    {
        uint halfW = System.Math.Max(1u, ctx.RenderWidth / 2u);
        uint halfH = System.Math.Max(1u, ctx.RenderHeight / 2u);

        var cmd = ctx.CommandList;
        _mrtScratch[0] = aoFinal;
        cmd.SetRenderTargets(_mrtScratch.AsSpan(0, 1));
        cmd.SetViewport(new RHIViewport(0, 0, halfW, halfH));
        cmd.SetScissor(new RHIScissorRect(0, 0, (int)halfW, (int)halfH));
        cmd.SetPipeline(_aoBlurPipeline);
        cmd.SetConstantBuffer(RootSlots.LightingCb, ctx.Renderer.LightingConstantBuffer, ctx.Renderer.LightingConstantBufferOffset);
        cmd.SetTexture(0, aoRaw);

        var rc = new AoBlurRootConstants
        {
            AoRawIdx = ctx.Renderer.RHIDevice.GetBindlessIndex(aoRaw).Index,
            DepthSigma = 0.05f,
            InvHalfRes = new Vector2(1.0f / halfW, 1.0f / halfH)
        };
        MemoryMarshal.Cast<AoBlurRootConstants, uint>(MemoryMarshal.CreateReadOnlySpan(ref rc, 1)).CopyTo(_rootConstScratch);
        cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 8));
        cmd.DrawInstanced(3);
        ctx.Renderer.IncrementDrawCalls();
    }

}
