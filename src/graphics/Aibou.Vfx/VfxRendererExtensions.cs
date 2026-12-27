using Aibou.Rendering;

namespace Aibou.Vfx;

/// <summary>Standard renderer integration for GPU effects.</summary>
public static class VfxRendererExtensions
{
    /// <summary>Registers a VFX pass after transparent lighting and before HDR post processing.</summary>
    public static RendererOptions UseVfx(this RendererOptions options, VfxRenderPass pass)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(pass);
        return options.ConfigureDefault3DRecipe(recipe => recipe.Add(pass));
    }
}
