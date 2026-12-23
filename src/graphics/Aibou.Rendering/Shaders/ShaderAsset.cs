using System.Security.Cryptography;
using System.Text;
using Aibou.Rhi.Shaders.Graph;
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
        ShadingModelId defaultShadingModel,
        string? surfacePath = null)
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

    /// <summary>
    /// Assigns the <see cref="ShaderPassSource"/> for the specified <paramref name="pass"/>.
    /// </summary>
    [Obsolete("Use the generated-module overload; this string-based adapter is scheduled for removal in ADR-0034 S6.1.")]
    public void SetPass(ShaderPassId pass, ShaderPassSource source)
    {
        AssignPass(pass, source);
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
            GraphAsset = GraphAsset
        };
        Array.Copy(_passes, clone._passes, _passes.Length);
        Array.Copy(_programReferences, clone._programReferences, _programReferences.Length);
        clone.AssignPass(pass, source, program);
        return clone;
    }

    private static string? Fingerprint(string? source) =>
        string.IsNullOrEmpty(source)
            ? null
            : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source)));
}
