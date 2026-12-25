using Aibou.Shaders;
using Aibou.Shaders.Contracts;

namespace Aibou.Rendering.Shaders;

/// <summary>Immutable developer-facing snapshot of a registered surface and its selected variant context.</summary>
public sealed class ShaderSurfaceDiagnosticsSnapshot
{
    internal ShaderSurfaceDiagnosticsSnapshot(
        ShaderSurfaceReference? surfaceReference,
        Guid contractAssetId,
        Guid surfaceId,
        string surfaceName,
        ShaderSurfaceFamily family,
        string familySelectionReason,
        IReadOnlyList<string> providers,
        IReadOnlyList<ShaderSurfaceBindingDiagnostic> bindings,
        IReadOnlyList<ShaderSurfaceBindingDiagnostic> rendererBindings,
        int layoutVersion,
        IReadOnlyList<ShaderSurfaceParameterDescriptor> parameters,
        IReadOnlyList<ShaderSurfaceRuntimeParameterDiagnostic> runtimeParameters,
        PipelineVariantKey? selectedVariant,
        string variantSelectionReason,
        IReadOnlyList<ShaderSurfaceUnsupportedPathDiagnostic> unsupportedPaths,
        IReadOnlyList<ShaderSurfaceVariantDiagnostic> cachedVariants)
    {
        SurfaceReference = surfaceReference;
        ContractAssetId = contractAssetId;
        SurfaceId = surfaceId;
        SurfaceName = surfaceName;
        Family = family;
        FamilySelectionReason = familySelectionReason;
        Providers = providers;
        Bindings = bindings;
        RendererBindings = rendererBindings;
        LayoutVersion = layoutVersion;
        Parameters = parameters;
        RuntimeParameters = runtimeParameters;
        SelectedVariant = selectedVariant;
        VariantSelectionReason = variantSelectionReason;
        UnsupportedPaths = unsupportedPaths;
        CachedVariants = cachedVariants;
    }

    /// <summary>Gets the stable typed surface reference, if this asset came from a typed surface.</summary>
    public ShaderSurfaceReference? SurfaceReference { get; }

    /// <summary>Gets the stable shader contract asset ID, or <see cref="Guid.Empty"/> when unavailable.</summary>
    public Guid ContractAssetId { get; }

    /// <summary>Gets the stable surface ID, or <see cref="Guid.Empty"/> when unavailable.</summary>
    public Guid SurfaceId { get; }

    /// <summary>Gets the declared surface name or, when unavailable, the shader asset name.</summary>
    public string SurfaceName { get; }

    /// <summary>Gets the family selected by the typed surface declaration or shader default.</summary>
    public ShaderSurfaceFamily Family { get; }

    /// <summary>Gets why the reported family was selected.</summary>
    public string FamilySelectionReason { get; }

    /// <summary>Gets the generated provider method names attached to this surface.</summary>
    public IReadOnlyList<string> Providers { get; }

    /// <summary>Gets the contract resource bindings available to the surface.</summary>
    public IReadOnlyList<ShaderSurfaceBindingDiagnostic> Bindings { get; }

    /// <summary>Gets renderer-owned bindings used by surface hooks, separate from author-declared resources.</summary>
    public IReadOnlyList<ShaderSurfaceBindingDiagnostic> RendererBindings { get; }

    /// <summary>Gets the version of the surface parameter layout, or zero when no typed surface is available.</summary>
    public int LayoutVersion { get; }

    /// <summary>Gets the declared parameter names, rows, shapes, and defaults.</summary>
    public IReadOnlyList<ShaderSurfaceParameterDescriptor> Parameters { get; }

    /// <summary>Gets the live parameter values from the supplied material instance, or an empty list when none was supplied.</summary>
    public IReadOnlyList<ShaderSurfaceRuntimeParameterDiagnostic> RuntimeParameters { get; }

    /// <summary>Gets the unique cached pipeline key when exactly one variant exists, otherwise <see langword="null"/>.</summary>
    public PipelineVariantKey? SelectedVariant { get; }

    /// <summary>Gets why the cached variant is selected, or why no unique cached variant can be selected.</summary>
    public string VariantSelectionReason { get; }

    /// <summary>Gets paths rejected by the supplied variant plan and their actionable reasons.</summary>
    public IReadOnlyList<ShaderSurfaceUnsupportedPathDiagnostic> UnsupportedPaths { get; }

    /// <summary>Gets all actual pipeline variants currently cached for this surface's shader asset ID.</summary>
    public IReadOnlyList<ShaderSurfaceVariantDiagnostic> CachedVariants { get; }
}
