using Aibou.Rendering.Shaders;
using Aibou.Shaders.Contracts;

namespace Aibou.Rendering.Materials;

/// <summary>Resolves stable generated surface references to their rendering-side shader assets.</summary>
public interface IShaderSurfaceResolver
{
    /// <summary>Returns the rendering asset corresponding to <paramref name="surface"/>.</summary>
    ShaderAsset ResolveSurface(ShaderSurfaceReference surface);

    /// <summary>Returns the descriptor containing the parameter layout for <paramref name="surface"/>.</summary>
    /// <remarks>
    /// The default implementation preserves compatibility with resolvers that only provide shader assets. Such
    /// resolvers describe an empty version-1 surface layout.
    /// </remarks>
    ShaderSurfaceDescriptor ResolveSurfaceDescriptor(ShaderSurfaceReference surface) =>
        new(surface.SurfaceId.ToString("D"), surface.SurfaceId.ToString("D"));
}
