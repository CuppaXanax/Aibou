using System.Runtime.CompilerServices;
using Aibou.Content.Assets;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;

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
        _rsmAlbedo = builder.DeclareTransientTexture("RsmAlbedo", new RhiTextureDesc(
            res, res, RhiFormat.R8G8B8A8_UNorm, RhiTextureUsage.RenderTarget | RhiTextureUsage.ShaderResource, DebugName: "RsmAlbedo"));
        _rsmNormal = builder.DeclareTransientTexture("RsmNormal", new RhiTextureDesc(
            res, res, RhiFormat.R8G8B8A8_UNorm, RhiTextureUsage.RenderTarget | RhiTextureUsage.ShaderResource, DebugName: "RsmNormal"));
        _rsmPosition = builder.DeclareTransientTexture("RsmPosition", new RhiTextureDesc(
            res, res, RhiFormat.R16G16B16A16_Float, RhiTextureUsage.RenderTarget | RhiTextureUsage.ShaderResource, DebugName: "RsmPosition"));
        _rsmDepth = builder.DeclareTransientTexture("RsmDepth", new RhiTextureDesc(
            res, res, RhiFormat.D32_Float, RhiTextureUsage.DepthStencil | RhiTextureUsage.ShaderResource, DebugName: "RsmDepth"));

        builder.UseTexture(_rsmAlbedo, RhiResourceState.RenderTarget);
        builder.UseTexture(_rsmNormal, RhiResourceState.RenderTarget);
        builder.UseTexture(_rsmPosition, RhiResourceState.RenderTarget);
        builder.UseTexture(_rsmDepth, RhiResourceState.DepthWrite);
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
    private IRhiDevice? _overrideDevice;
    private RhiPipelineHandle _rsmPipeline;
    internal RhiPipelineHandle RsmPipeline => _rsmPipeline;

    internal void InitializeMainOverride(RendererSubsystem renderer, string? source)
    {
        var device = renderer.RhiDevice;
        _overrideDevice = device;
        if (source is null)
        {
            if (_rsmPipeline.IsValid)
            {
                device.DestroyPipeline(_rsmPipeline);
            }

            _rsmPipeline = RhiPipelineHandle.Invalid;
            return;
        }
        var compiler = renderer.Compiler ?? throw new InvalidOperationException("A shader compiler is required.");
        var vertexLayout = ScenePipelineVertexLayout.Create();
        BuiltInShaderSources builtIn = renderer.BuiltInShaderSources
            ?? throw new InvalidOperationException("A graph emitter is required for built-in RSM shaders.");
        var rsmVs = compiler.Compile(new ShaderCompileRequest("AibouRsmVS", BuiltInShaders.SelectSource(device, source, () => builtIn.RsmCasterWgsl), "RsmVS", ShaderStage.Vertex));
        var rsmPs = compiler.Compile(new ShaderCompileRequest("AibouRsmPS", BuiltInShaders.SelectSource(device, source, () => builtIn.RsmCasterWgsl), "RsmPS", ShaderStage.Pixel));
        var old__rsmPipeline = _rsmPipeline;
        _rsmPipeline = device.CreateGraphicsPipeline(new RhiGraphicsPipelineDesc
        {
            VertexShaderBytecode = rsmVs.Bytecode,
            PixelShaderBytecode = rsmPs.Bytecode,
            VertexLayout = vertexLayout,
            VertexStrideBytes = (uint)Unsafe.SizeOf<AibouVertex>(),
            ColorTargetFormats = [RhiFormat.R8G8B8A8_UNorm, RhiFormat.R8G8B8A8_UNorm, RhiFormat.R16G16B16A16_Float],
            DepthTargetFormat = RhiFormat.D32_Float,
            CullMode = RhiCullMode.None,
            DepthMode = RhiDepthMode.ReadWriteLessEqual,
            BindingModel = RhiBindingModel.Main,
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
