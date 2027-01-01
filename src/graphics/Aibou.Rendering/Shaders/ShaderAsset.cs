using System.Security.Cryptography;
using System.Text;
using Aibou.RHI;
using Aibou.RHI.Shaders.Graph;
using Aibou.Shaders;
using Aibou.Shaders.Contracts;

namespace Aibou.Rendering.Shaders;

/// <summary>
/// Represents a registered modular shader program with per-pass sources, supported feature flags, and an optional surface include.
/// </summary>
public sealed class ShaderAsset
{
    private readonly ShaderPassSource?[] _passes = new ShaderPassSource?[(int)ShaderPassId.Count];
    private readonly ShaderProgramReference?[] _programReferences = new ShaderProgramReference?[(int)ShaderPassId.Count];

    /// <summary>
    /// Gets the unique numeric identifier of this shader asset.
    /// </summary>
    public ushort Id { get; }

    /// <summary>
    /// Gets the logical name of this shader asset (for example <c>Aibou/Standard</c>).
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Gets the bitmask of <see cref="ShaderFeatureFlags"/> supported by this shader asset.
    /// </summary>
    public ShaderFeatureFlags SupportedFeatures { get; }

    /// <summary>
    /// Gets the default <see cref="ShadingModelId"/> associated with this shader asset.
    /// </summary>
    public ShadingModelId DefaultShadingModel { get; }

    /// <summary>
    /// Gets the language-neutral, extensionless surface path bound to the virtual <c>&lt;AibouSurface&gt;</c> include, if any.
    /// </summary>
    public string? SurfacePath { get; }

    /// <summary>
    /// Gets the maximum object-space displacement declared by the generated surface module.
    /// A value greater than zero enables the vertex modifier hook.
    /// </summary>
    public float MaxDisplacement { get; private set; }

    /// <summary>Gets whether the generated surface module provides a coverage hook.</summary>
    public bool HasCoverage { get; private set; }

    /// <summary>Gets whether the generated surface module provides an evaluator.</summary>
    public bool HasEvaluator { get; private set; }

    /// <summary>Gets whether the generated surface module provides a per-light evaluator.</summary>
    public bool HasLightEvaluator { get; private set; }

    /// <summary>Gets whether the surface provides final forward lighting.</summary>
    public bool HasSurfaceLighting { get; private set; }

    /// <summary>Gets the stable typed surface represented by this shader asset, if it was registered from a generated surface.</summary>
    public ShaderSurfaceReference? SurfaceReference { get; private set; }

    /// <summary>Gets the typed surface declaration used to create this shader asset.</summary>
    public ShaderSurfaceDescriptor? SurfaceDescriptor { get; private set; }

    /// <summary>Gets the generated providers composed into this surface.</summary>
    public IReadOnlyList<string> SurfaceProviderNames { get; private set; } = Array.Empty<string>();

    /// <summary>Gets resource declarations from the generated contract that owns this surface.</summary>
    public IReadOnlyList<ShaderResourceDescriptor> SurfaceResources { get; private set; } = Array.Empty<ShaderResourceDescriptor>();

    internal string? SurfaceModulePath { get; private set; }

    internal string[] SurfaceSourcePaths { get; private set; } = [];

    internal string[] SurfaceProgramEntryIds { get; private set; } = [];

    internal string? HlslSurfaceModuleFingerprint { get; private set; }

    internal string? WgslSurfaceModuleFingerprint { get; private set; }

    internal bool UsesVisibilityRemapVertexFactory { get; private set; }

    /// <summary>
    /// Gets the <see cref="ShaderGraph"/> that generated the surface sources of this shader asset, or <see langword="null"/> when the
    /// surface is supplied as hand-written source.
    /// </summary>
    public ShaderGraph? Graph => GraphCompilation?.Graph;

    /// <summary>
    /// Gets the bounded, serializable graph asset that generated this shader surface, if one was registered.
    /// </summary>
    public ShaderGraphAsset? GraphAsset { get; internal set; }

    /// <summary>
    /// Gets the compiled HLSL and WGSL surface sources generated from <see cref="Graph"/>, or <see langword="null"/> when the surface
    /// is supplied as hand-written source.
    /// </summary>
    public ShaderGraphCompilation? GraphCompilation
    {
        get => _graphCompilation;
        internal set
        {
            _graphCompilation = value;
            HlslSurfaceFingerprint = Fingerprint(value?.Hlsl);
            WgslSurfaceFingerprint = Fingerprint(value?.Wgsl);
        }
    }

    internal string? HlslSurfaceFingerprint { get; private set; }

    internal string? WgslSurfaceFingerprint { get; private set; }

    private ShaderGraphCompilation? _graphCompilation;

    /// <summary>
    /// Initializes a new <see cref="ShaderAsset"/>.
    /// </summary>
    public ShaderAsset(
        ushort id,
        string name,
        ShaderFeatureFlags supportedFeatures,
        ShadingModelId defaultShadingModel)
        : this(id, name, supportedFeatures, defaultShadingModel, null)
    {
    }

    internal ShaderAsset(
        ushort id,
        string name,
        ShaderFeatureFlags supportedFeatures,
        ShadingModelId defaultShadingModel,
        string? surfacePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (!string.IsNullOrEmpty(surfacePath))
        {
            _ = ShaderLibrary.ResolveSurfacePath(surfacePath, wgsl: false);
        }

        Id = id;
        Name = name;
        SupportedFeatures = supportedFeatures;
        DefaultShadingModel = defaultShadingModel;
        SurfacePath = surfacePath;
    }

    internal void AssignPass(ShaderPassId pass, ShaderPassSource source, ShaderProgramReference? program = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        int idx = (int)pass;
        if ((uint)idx >= (uint)_passes.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(pass));
        }

        _passes[idx] = source;
        _programReferences[idx] = program;
        if (pass == ShaderPassId.ForwardMain)
        {
            UsesVisibilityRemapVertexFactory = false;
        }
    }

    internal void SetVisibilityRemapVertexFactory(bool supported)
    {
        UsesVisibilityRemapVertexFactory = supported;
    }

    /// <summary>
    /// Assigns a pass from a generated shader program composition. The contract supplies its source path and stage entries.
    /// </summary>
    public void SetPass(ShaderPassId pass, GeneratedShaderModule module, ShaderProgramReference program)
    {
        AssignPass(pass, ShaderProgramContractResolver.CreatePassSource(module, program), program);
    }

    /// <summary>Returns the generated typed program assigned to <paramref name="pass"/>, if any.</summary>
    public ShaderProgramReference? GetProgramReference(ShaderPassId pass)
    {
        int idx = (int)pass;
        return (uint)idx < (uint)_programReferences.Length ? _programReferences[idx] : null;
    }

    /// <summary>
    /// Returns the <see cref="ShaderPassSource"/> configured for <paramref name="pass"/>, or <see langword="null"/> if unsupported.
    /// </summary>
    public ShaderPassSource? GetPass(ShaderPassId pass)
    {
        int idx = (int)pass;
        return (uint)idx < (uint)_passes.Length ? _passes[idx] : null;
    }

    internal ShaderAsset CloneWithPass(
        ShaderPassId pass,
        ShaderPassSource source,
        ShaderProgramReference? program = null)
    {
        ShaderAsset clone = new(Id, Name, SupportedFeatures, DefaultShadingModel, SurfacePath)
        {
            GraphCompilation = GraphCompilation,
            GraphAsset = GraphAsset,
            SurfaceModulePath = SurfaceModulePath,
            HlslSurfaceModuleFingerprint = HlslSurfaceModuleFingerprint,
            WgslSurfaceModuleFingerprint = WgslSurfaceModuleFingerprint,
            MaxDisplacement = MaxDisplacement,
            HasCoverage = HasCoverage,
            HasEvaluator = HasEvaluator,
            HasLightEvaluator = HasLightEvaluator,
            HasSurfaceLighting = HasSurfaceLighting,
            SurfaceReference = SurfaceReference,
            SurfaceDescriptor = SurfaceDescriptor,
            SurfaceProviderNames = SurfaceProviderNames,
            SurfaceResources = SurfaceResources,
            SurfaceSourcePaths = SurfaceSourcePaths,
            SurfaceProgramEntryIds = SurfaceProgramEntryIds,
            UsesVisibilityRemapVertexFactory = UsesVisibilityRemapVertexFactory
        };
        Array.Copy(_passes, clone._passes, _passes.Length);
        Array.Copy(_programReferences, clone._programReferences, _programReferences.Length);
        clone.AssignPass(pass, source, program);
        return clone;
    }

    internal ShaderAsset CreateReloadSnapshot()
    {
        ShaderAsset snapshot = new(Id, Name, SupportedFeatures, DefaultShadingModel, SurfacePath)
        {
            GraphCompilation = GraphCompilation,
            GraphAsset = GraphAsset,
            SurfaceModulePath = SurfaceModulePath,
            HlslSurfaceModuleFingerprint = HlslSurfaceModuleFingerprint,
            WgslSurfaceModuleFingerprint = WgslSurfaceModuleFingerprint,
            MaxDisplacement = MaxDisplacement,
            HasCoverage = HasCoverage,
            HasEvaluator = HasEvaluator,
            HasLightEvaluator = HasLightEvaluator,
            HasSurfaceLighting = HasSurfaceLighting,
            SurfaceReference = SurfaceReference,
            SurfaceDescriptor = SurfaceDescriptor,
            SurfaceProviderNames = SurfaceProviderNames,
            SurfaceResources = SurfaceResources,
            SurfaceSourcePaths = SurfaceSourcePaths,
            SurfaceProgramEntryIds = SurfaceProgramEntryIds,
            UsesVisibilityRemapVertexFactory = UsesVisibilityRemapVertexFactory
        };
        Array.Copy(_passes, snapshot._passes, _passes.Length);
        Array.Copy(_programReferences, snapshot._programReferences, _programReferences.Length);
        return snapshot;
    }

    internal void RestoreReloadSnapshot(ShaderAsset snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.Id != Id || !string.Equals(snapshot.Name, Name, StringComparison.Ordinal))
        {
            throw new ArgumentException("A shader reload snapshot must have the same asset identity.", nameof(snapshot));
        }

        Array.Copy(snapshot._passes, _passes, _passes.Length);
        Array.Copy(snapshot._programReferences, _programReferences, _programReferences.Length);
        GraphCompilation = snapshot.GraphCompilation;
        GraphAsset = snapshot.GraphAsset;
        SurfaceModulePath = snapshot.SurfaceModulePath;
        HlslSurfaceModuleFingerprint = snapshot.HlslSurfaceModuleFingerprint;
        WgslSurfaceModuleFingerprint = snapshot.WgslSurfaceModuleFingerprint;
        MaxDisplacement = snapshot.MaxDisplacement;
        HasCoverage = snapshot.HasCoverage;
        HasEvaluator = snapshot.HasEvaluator;
        HasLightEvaluator = snapshot.HasLightEvaluator;
        HasSurfaceLighting = snapshot.HasSurfaceLighting;
        SurfaceReference = snapshot.SurfaceReference;
        SurfaceDescriptor = snapshot.SurfaceDescriptor;
        SurfaceProviderNames = snapshot.SurfaceProviderNames;
        SurfaceResources = snapshot.SurfaceResources;
        SurfaceSourcePaths = snapshot.SurfaceSourcePaths;
        SurfaceProgramEntryIds = snapshot.SurfaceProgramEntryIds;
        UsesVisibilityRemapVertexFactory = snapshot.UsesVisibilityRemapVertexFactory;
    }

    internal void SetSurfaceContract(
        ShaderSurfaceReference surface,
        ShaderSurfaceDescriptor descriptor,
        IReadOnlyList<ShaderResourceDescriptor> resources,
        IReadOnlyList<string> providerNames,
        string[] sourcePaths,
        string[] programEntryIds)
    {
        SurfaceReference = surface;
        SurfaceDescriptor = descriptor;
        SurfaceResources = resources;
        SurfaceProviderNames = providerNames;
        SurfaceSourcePaths = sourcePaths;
        SurfaceProgramEntryIds = programEntryIds;
    }

    internal void ConfigureSurfaceModule(
        string? surfaceModulePath,
        string? hlslSource,
        string? wgslSource,
        float maxDisplacement,
        bool hasCoverage,
        bool hasEvaluator,
        bool hasLightEvaluator = false,
        bool hasSurfaceLighting = false)
    {
        if (!float.IsFinite(maxDisplacement) || maxDisplacement < 0.0f)
        {
            throw new ArgumentOutOfRangeException(nameof(maxDisplacement), "Maximum displacement must be finite and non-negative.");
        }

        bool hasHooks = maxDisplacement > 0.0f || hasCoverage || hasLightEvaluator || hasSurfaceLighting;
        if (hasHooks && string.IsNullOrWhiteSpace(surfaceModulePath))
        {
            throw new ArgumentException("A generated surface module path is required when a surface hook is present.", nameof(surfaceModulePath));
        }

        if (!string.IsNullOrWhiteSpace(surfaceModulePath))
        {
            _ = ShaderLibrary.ResolveSurfacePath(surfaceModulePath, wgsl: false);
        }

        SurfaceModulePath = surfaceModulePath;
        HlslSurfaceModuleFingerprint = Fingerprint(hlslSource);
        WgslSurfaceModuleFingerprint = Fingerprint(wgslSource);
        MaxDisplacement = maxDisplacement;
        HasCoverage = hasCoverage;
        HasEvaluator = hasEvaluator;
        HasLightEvaluator = hasLightEvaluator;
        HasSurfaceLighting = hasSurfaceLighting;
    }

    private static string? Fingerprint(string? source) =>
        string.IsNullOrEmpty(source)
            ? null
            : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source)));
}
