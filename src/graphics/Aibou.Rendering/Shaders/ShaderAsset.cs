using Aibou.Rhi.Shaders.Graph;

namespace Aibou.Rendering.Shaders;

/// <summary>
/// Represents a registered modular shader program with per-pass sources, supported feature flags, and an optional surface include.
/// </summary>
public sealed class ShaderAsset
{
    private readonly ShaderPassSource?[] _passes = new ShaderPassSource?[(int)ShaderPassId.Count];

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
    /// Gets the logical HLSL path bound to the virtual <c>&lt;AibouSurface&gt;</c> include, if any.
    /// </summary>
    public string? SurfaceHlslPath { get; }

    /// <summary>
    /// Gets the logical WGSL path bound to the virtual <c>&lt;AibouSurface&gt;</c> include, if any.
    /// </summary>
    public string? SurfaceWgslPath { get; }

    /// <summary>
    /// Gets or sets an optional monolithic HLSL source override used by legacy <c>ReloadShaders(customMainHlsl)</c>.
    /// </summary>
    public string? LegacyHlslOverride { get; set; }

    /// <summary>
    /// Gets the <see cref="ShaderGraph"/> that generated the surface sources of this shader asset, or <see langword="null"/> when the
    /// surface is supplied as hand-written source.
    /// </summary>
    public ShaderGraph? Graph => GraphCompilation?.Graph;

    /// <summary>
    /// Gets the compiled HLSL and WGSL surface sources generated from <see cref="Graph"/>, or <see langword="null"/> when the surface
    /// is supplied as hand-written source.
    /// </summary>
    public ShaderGraphCompilation? GraphCompilation { get; internal set; }

    /// <summary>
    /// Initializes a new <see cref="ShaderAsset"/>.
    /// </summary>
    public ShaderAsset(
        ushort id,
        string name,
        ShaderFeatureFlags supportedFeatures,
        ShadingModelId defaultShadingModel,
        string? surfaceHlslPath = null,
        string? surfaceWgslPath = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Id = id;
        Name = name;
        SupportedFeatures = supportedFeatures;
        DefaultShadingModel = defaultShadingModel;
        SurfaceHlslPath = surfaceHlslPath;
        SurfaceWgslPath = surfaceWgslPath;
    }

    /// <summary>
    /// Assigns the <see cref="ShaderPassSource"/> for the specified <paramref name="pass"/>.
    /// </summary>
    public void SetPass(ShaderPassId pass, ShaderPassSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        int idx = (int)pass;
        if ((uint)idx >= (uint)_passes.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(pass));
        }

        _passes[idx] = source;
    }

    /// <summary>
    /// Returns the <see cref="ShaderPassSource"/> configured for <paramref name="pass"/>, or <see langword="null"/> if unsupported.
    /// </summary>
    public ShaderPassSource? GetPass(ShaderPassId pass)
    {
        int idx = (int)pass;
        return (uint)idx < (uint)_passes.Length ? _passes[idx] : null;
    }
}
