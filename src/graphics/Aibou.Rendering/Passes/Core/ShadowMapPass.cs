using System.Runtime.CompilerServices;
using Aibou.Content.Assets;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.RHI;

namespace Aibou.Rendering.Passes;

/// <summary>
/// Renders scene geometry into a 2x2 directional cascaded shadow map atlas during <see cref="RenderPassStage.Shadow"/>.
/// </summary>
internal sealed class ShadowMapPass(uint cascadeSize) : IRenderPass, IAsyncComputeIndependentPass, IDisposable
{
    public RenderPassScope Scope => RenderPassScope.PerView;

    private RenderGraphResourceId _shadowDepth;

    public string Name => "ShadowMapPass";
    public RenderPassStage Stage => RenderPassStage.Shadow;
    public int Order => 0;
    public bool CanRecordConcurrently => true;

    public void Setup(RenderGraphBuilder builder)
    {
        uint tile = System.Math.Max(64u, cascadeSize);
        uint atlas = tile * 2u;
        _shadowDepth = builder.DeclareTransientTexture("ShadowMap", new RHITextureDesc(
            atlas,
            atlas,
            RHIFormat.D32_Float,
            RHITextureUsage.DepthStencil | RHITextureUsage.ShaderResource,
            DebugName: "ShadowMap"));
        builder.UseTexture(_shadowDepth, RHIResourceState.DepthWrite);
    }

    public void Execute(RenderGraphContext ctx)
    {
        var depth = ctx.GetTexture(_shadowDepth);
        uint tile = System.Math.Max(64u, cascadeSize);
        ctx.Renderer.Draws.ExecuteShadowCascadeDraws(ctx, depth, tile);
    }
    private IRHIDevice? _overrideDevice;
    private RHIPipelineHandle _shadowPipeline;
    internal RHIPipelineHandle ShadowPipeline => _shadowPipeline;

    internal void InitializeMainOverride(RendererSubsystem renderer, RendererSubsystem.MainOverride? source)
    {
        var device = renderer.RHIDevice;
        _overrideDevice = device;
        if (source is null)
        {
            if (_shadowPipeline.IsValid)
            {
                device.DestroyPipeline(_shadowPipeline);
            }

            _shadowPipeline = RHIPipelineHandle.Invalid;
            return;
        }
        var vertexLayout = ScenePipelineVertexLayout.Create();
        var shadowVs = source.ShadowVS;
        var old__shadowPipeline = _shadowPipeline;
        _shadowPipeline = device.CreateGraphicsPipeline(new RHIGraphicsPipelineDesc
        {
            VertexShaderBytecode = shadowVs.Bytecode,
            PixelShaderBytecode = ReadOnlyMemory<byte>.Empty,
            VertexLayout = vertexLayout,
            VertexStrideBytes = (uint)Unsafe.SizeOf<AibouVertex>(),
            ColorTargetFormats = [],
            DepthTargetFormat = RHIFormat.D32_Float,
            CullMode = RHICullMode.None,
            DepthMode = RHIDepthMode.ReadWriteLessEqual,
            BindingModel = RHIBindingModel.Main,
            VertexEntryPoint = "ShadowVS",
            PixelEntryPoint = string.Empty,
            DebugName = "ShadowDepthPSO"
        });
        if (old__shadowPipeline.IsValid)
        {
            device.DestroyPipeline(old__shadowPipeline);
        }
    }

    public void Dispose()
    {
        if (_overrideDevice is not { } device)
        {
            return;
        }

        if (_shadowPipeline.IsValid)
        {
            device.DestroyPipeline(_shadowPipeline);
        }

        _overrideDevice = null;
    }
}
