using Aibou.Rendering.RenderGraph;
using Aibou.RHI;

namespace Aibou.Rendering.Passes;

/// <summary>Declares the lighting textures that ray-hit shading samples in addition to a pass's own inputs.</summary>
internal static class RaySurfaceInputs
{
    internal static void Declare(RenderGraphBuilder builder, RendererOptions options)
    {
        Use(builder, "ShadowMap");
        Use(builder, "LocalShadowAtlas");
        if (options.EnableSky)
        {
            Use(builder, "IblAtlas");
        }
        if (options.EnableProbeGi)
        {
            Use(builder, ProbeAtlasNames.A);
            Use(builder, ProbeAtlasNames.B);
        }
    }

    internal static void Use(RenderGraphBuilder builder, string name)
    {
        RenderGraphResourceId texture = builder.FindTexture(name);
        if (texture.IsValid)
        {
            builder.UseTexture(texture, RHIResourceState.ShaderResource);
        }
    }
}
