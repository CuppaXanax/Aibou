using System.Runtime.CompilerServices;
using Aibou.Content.Assets;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.RHI;

namespace Aibou.Rendering.Passes;

/// <summary>
/// Renders light-aligned albedo, world normal, world position, and depth buffers for reflective shadow map global illumination.
/// </summary>
internal sealed class ReflectiveShadowMapPass(uint size) : IRenderPass, IDisposable
{
    public RenderPassScope Scope => RenderPassScope.BeforeViews;

    private RenderGraphResourceId _rsmAlbedo;
    private RenderGraphResourceId _rsmNormal;
    private RenderGraphResourceId _rsmPosition;
    private RenderGraphResourceId _rsmDepth;

    public string Name => "ReflectiveShadowMapPass";
    public RenderPassStage Stage => RenderPassStage.Shadow;
    public int Order => 10;

    public void Setup(RenderGraphBuilder builder)
    {
        uint res = System.Math.Max(32u, size);
        _rsmAlbedo = builder.DeclareTransientTexture("RsmAlbedo", new RHITextureDesc(
            res, res, RHIFormat.R8G8B8A8_UNorm, RHITextureUsage.RenderTarget | RHITextureUsage.ShaderResource, DebugName: "RsmAlbedo"));
        _rsmNormal = builder.DeclareTransientTexture("RsmNormal", new RHITextureDesc(
            res, res, RHIFormat.R8G8B8A8_UNorm, RHITextureUsage.RenderTarget | RHITextureUsage.ShaderResource, DebugName: "RsmNormal"));
        _rsmPosition = builder.DeclareTransientTexture("RsmPosition", new RHITextureDesc(
            res, res, RHIFormat.R16G16B16A16_Float, RHITextureUsage.RenderTarget | RHITextureUsage.ShaderResource, DebugName: "RsmPosition"));
        _rsmDepth = builder.DeclareTransientTexture("RsmDepth", new RHITextureDesc(
            res, res, RHIFormat.D32_Float, RHITextureUsage.DepthStencil | RHITextureUsage.ShaderResource, DebugName: "RsmDepth"));

        builder.UseTexture(_rsmAlbedo, RHIResourceState.RenderTarget);
        builder.UseTexture(_rsmNormal, RHIResourceState.RenderTarget);
        builder.UseTexture(_rsmPosition, RHIResourceState.RenderTarget);
        builder.UseTexture(_rsmDepth, RHIResourceState.DepthWrite);
    }

    public void Execute(RenderGraphContext ctx)
    {
        if (!ctx.Renderer.UpdateGiThisFrame)
        {
            return;
        }

        ctx.Renderer.Draws.ExecuteRsmDraws(
            ctx,
            ctx.GetTexture(_rsmAlbedo),
            ctx.GetTexture(_rsmNormal),
            ctx.GetTexture(_rsmPosition),
            ctx.GetTexture(_rsmDepth),
            System.Math.Max(32u, size));
    }
    private IRHIDevice? _overrideDevice;
    private RHIPipelineHandle _rsmPipeline;
    internal RHIPipelineHandle RsmPipeline => _rsmPipeline;

    internal void InitializeMainOverride(RendererSubsystem renderer, RendererSubsystem.MainOverride? source)
    {
        var device = renderer.RHIDevice;
        _overrideDevice = device;
        if (source is null)
        {
            if (_rsmPipeline.IsValid)
            {
                device.DestroyPipeline(_rsmPipeline);
            }

            _rsmPipeline = RHIPipelineHandle.Invalid;
            return;
        }
        var vertexLayout = ScenePipelineVertexLayout.Create();
        var rsmVs = source.RsmVS;
        var rsmPs = source.RsmPS;
        var old__rsmPipeline = _rsmPipeline;
        _rsmPipeline = device.CreateGraphicsPipeline(new RHIGraphicsPipelineDesc
        {
            VertexShaderBytecode = rsmVs.Bytecode,
            PixelShaderBytecode = rsmPs.Bytecode,
            VertexLayout = vertexLayout,
            VertexStrideBytes = (uint)Unsafe.SizeOf<AibouVertex>(),
            ColorTargetFormats = [RHIFormat.R8G8B8A8_UNorm, RHIFormat.R8G8B8A8_UNorm, RHIFormat.R16G16B16A16_Float],
            DepthTargetFormat = RHIFormat.D32_Float,
            CullMode = RHICullMode.None,
            DepthMode = RHIDepthMode.ReadWriteLessEqual,
            BindingModel = RHIBindingModel.Main,
            VertexEntryPoint = "RsmVS",
            PixelEntryPoint = "RsmPS",
            DebugName = "ReflectiveShadowMapPSO"
        });
        if (old__rsmPipeline.IsValid)
        {
            device.DestroyPipeline(old__rsmPipeline);
        }
    }

    public void Dispose()
    {
        if (_overrideDevice is not { } device)
        {
            return;
        }

        if (_rsmPipeline.IsValid)
        {
            device.DestroyPipeline(_rsmPipeline);
        }

        _overrideDevice = null;
    }
}
