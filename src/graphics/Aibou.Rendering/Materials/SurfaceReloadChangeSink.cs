using Aibou.Core.Reload;
using Aibou.Shaders;
using Aibou.Shaders.Contracts;

namespace Aibou.Rendering.Materials;

/// <summary>Refreshes one generated surface when an <see cref="AssetKind.Code"/> change reaches a frame boundary.</summary>
public sealed class SurfaceReloadChangeSink : IChangeSink
{
    private readonly MaterialRegistry _registry;
    private readonly ShaderSurfaceReference _surface;
    private readonly Func<GeneratedShaderModule> _moduleFactory;
    private readonly Action<IReadOnlyList<string>>? _onError;

    internal SurfaceReloadChangeSink(
        MaterialRegistry registry,
        ShaderSurfaceReference surface,
        Func<GeneratedShaderModule> moduleFactory,
        Action<IReadOnlyList<string>>? onError)
    {
        _registry = registry;
        _surface = surface;
        _moduleFactory = moduleFactory;
        _onError = onError;
    }

    /// <inheritdoc />
    public void OnAssetChanged(in AssetChange change)
    {
        if (change.Kind != AssetKind.Code)
        {
            return;
        }

        IReadOnlyList<string> errors;
        try
        {
            GeneratedShaderModule module = _moduleFactory();
            if (_registry.TryReloadSurface(_surface, module, out errors))
            {
                return;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            errors = [$"[{_surface.ContractAssetId:D}/{_surface.SurfaceId:D}] {ex.Message}"];
        }

        _onError?.Invoke(errors);
    }
}
