using Aibou.Rendering.Shaders;
using Aibou.Shaders.Contracts;

namespace Aibou.Rendering.Materials;

/// <summary>Resolves stable generated surface references to their rendering-side shader assets.</summary>
public interface IShaderSurfaceResolver
{
    /// <summary>Returns the rendering asset corresponding to <paramref name="surface"/>.</summary>
    ShaderAsset ResolveSurface(ShaderSurfaceReference surface);
}
