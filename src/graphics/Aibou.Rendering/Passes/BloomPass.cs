using Aibou.Rendering.RenderGraph;
using Aibou.Rhi;

namespace Aibou.Rendering.Passes;

/// <summary>Builds an opt-in five-level HDR bloom pyramid before tone mapping.</summary>
internal sealed class BloomPass(RendererOptions options) : IRenderPass
{
    private const int Levels = 5;
    private static readonly string[] LevelNames = ["BloomTexture", "BloomMip1", "BloomMip2", "BloomMip3", "BloomMip4"];
    private readonly RenderGraphResourceId[] _levels = new RenderGraphResourceId[Levels];
    private readonly uint[] _widths = new uint[Levels];
    private readonly uint[] _heights = new uint[Levels];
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
        _source = builder.FindTexture("HdrColor");
        builder.UseTexture(_source, RhiResourceState.ShaderResource);
        for (int i = 0; i < Levels; i++)
        {
            _widths[i] = System.Math.Max(1u, options.RenderWidth >> (i + 1));
            _heights[i] = System.Math.Max(1u, options.RenderHeight >> (i + 1));
            _levels[i] = builder.DeclareTransientTexture(LevelNames[i],
                new RhiTextureDesc(_widths[i], _heights[i], RhiFormat.R16G16B16A16_Float,
                    RhiTextureUsage.RenderTarget | RhiTextureUsage.ShaderResource,
                    DebugName: LevelNames[i]));
            builder.UseTexture(_levels[i], RhiResourceState.ShaderResource);
        }
    }

    /// <summary>Downsamples with first-level Karis weights, then upsamples additively through the pyramid.</summary>
    public void Execute(RenderGraphContext ctx)
    {
        RhiTextureHandle source = ctx.GetTexture(_source);
        for (int i = 0; i < Levels; i++)
        {
            ctx.Renderer.ExecuteBloom(ctx, source, ctx.GetTexture(_levels[i]),
                _widths[i], _heights[i], i == 0 ? ctx.Scene.BloomThreshold : 0f, false, i == 0);
            source = ctx.GetTexture(_levels[i]);
        }
        for (int i = Levels - 1; i > 0; i--)
        {
            ctx.Renderer.ExecuteBloom(ctx, ctx.GetTexture(_levels[i]), ctx.GetTexture(_levels[i - 1]),
                _widths[i - 1], _heights[i - 1], 0f, true);
        }
    }
}
