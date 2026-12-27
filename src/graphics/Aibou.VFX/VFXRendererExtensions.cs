using Aibou.Rendering;

namespace Aibou.VFX;

/// <summary>Standard renderer integration for GPU effects.</summary>
public static class VFXRendererExtensions
{
    /// <summary>Registers a VFX pass after transparent lighting and before HDR post processing.</summary>
    public static RendererOptions UseVFX(this RendererOptions options, VFXRenderPass pass)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(pass);
        return options.ConfigureDefault3DRecipe(recipe => recipe.Add(pass));
    }
}
