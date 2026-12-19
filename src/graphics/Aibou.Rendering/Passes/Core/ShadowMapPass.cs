using System.Runtime.CompilerServices;
using Aibou.Content.Assets;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;

namespace Aibou.Rendering.Passes;

/// <summary>
/// Renders scene geometry into a 2x2 directional cascaded shadow map atlas during <see cref="RenderPassStage.Shadow"/>.
/// </summary>
internal sealed class ShadowMapPass(uint cascadeSize) : IRenderPass, IDisposable
{
    public RenderPassScope Scope => RenderPassScope.PerView;

    private RenderGraphResourceId _shadowDepth;

    public string Name => "ShadowMapPass";
    public RenderPassStage Stage => RenderPassStage.Shadow;
    public int Order => 0;

    public void Setup(RenderGraphBuilder builder)
    {
        uint tile = System.Math.Max(64u, cascadeSize);
        uint atlas = tile * 2u;
        _shadowDepth = builder.DeclareTransientTexture("ShadowMap", new RhiTextureDesc(
            atlas,
            atlas,
            RhiFormat.D32_Float,
            RhiTextureUsage.DepthStencil | RhiTextureUsage.ShaderResource,
            DebugName: "ShadowMap"));
        builder.UseTexture(_shadowDepth, RhiResourceState.DepthWrite);
    }

    public void Execute(RenderGraphContext ctx)
    {
        var depth = ctx.GetTexture(_shadowDepth);
        uint tile = System.Math.Max(64u, cascadeSize);
        ctx.Renderer.Draws.ExecuteShadowCascadeDraws(ctx, depth, tile);
    }
    private IRhiDevice? _overrideDevice;
    private RhiPipelineHandle _shadowPipeline;
    internal RhiPipelineHandle ShadowPipeline => _shadowPipeline;

    internal void InitializeMainOverride(RendererSubsystem renderer, string? source)
    {
        var device = renderer.RhiDevice;
        _overrideDevice = device;
        if (source is null)
        {
            if (_shadowPipeline.IsValid)
            {
                device.DestroyPipeline(_shadowPipeline);
            }

            _shadowPipeline = RhiPipelineHandle.Invalid;
            return;
        }
        var compiler = renderer.Compiler ?? throw new InvalidOperationException("A shader compiler is required.");
        var vertexLayout = ScenePipelineVertexLayout.Create();
        BuiltInShaderSources builtIn = renderer.BuiltInShaderSources
            ?? throw new InvalidOperationException("A graph emitter is required for built-in shadow shaders.");
        var shadowVs = compiler.Compile(new ShaderCompileRequest("AibouShadowVS", BuiltInShaders.SelectSource(device, source, () => builtIn.ShadowCasterWgsl), "ShadowVS", ShaderStage.Vertex));
        var old__shadowPipeline = _shadowPipeline;
        _shadowPipeline = device.CreateGraphicsPipeline(new RhiGraphicsPipelineDesc
        {
            VertexShaderBytecode = shadowVs.Bytecode,
            PixelShaderBytecode = ReadOnlyMemory<byte>.Empty,
            VertexLayout = vertexLayout,
            VertexStrideBytes = (uint)Unsafe.SizeOf<AibouVertex>(),
            ColorTargetFormats = [],
            DepthTargetFormat = RhiFormat.D32_Float,
            CullMode = RhiCullMode.None,
            DepthMode = RhiDepthMode.ReadWriteLessEqual,
            BindingModel = RhiBindingModel.Main,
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
