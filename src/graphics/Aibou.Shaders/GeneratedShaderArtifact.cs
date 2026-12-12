namespace Aibou.Shaders;

/// <summary>
/// Describes one generated representation of a shader module.
/// </summary>
public sealed class GeneratedShaderArtifact
{
    /// <summary>
    /// Initializes a generated shader artifact.
    /// </summary>
    /// <param name="language">The language or binary format of the artifact.</param>
    /// <param name="source">The generated source or encoded artifact.</param>
    /// <param name="logicalPath">The logical path used to resolve the artifact.</param>
    /// <param name="profile">An optional language-specific version or profile.</param>
    /// <param name="bindings">An optional resource binding manifest for this artifact.</param>
    public GeneratedShaderArtifact(
        ShaderLanguage language,
        string source,
        string logicalPath,
        string? profile = null,
        IReadOnlyList<ShaderBindingEntry>? bindings = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(logicalPath);
        Language = language;
        Source = source;
        LogicalPath = logicalPath;
        Profile = profile;
        Bindings = bindings;
    }

    /// <summary>
    /// Gets the language or binary format of the artifact.
    /// </summary>
    public ShaderLanguage Language { get; }

    /// <summary>
    /// Gets the generated source or encoded artifact.
    /// </summary>
    public string Source { get; }

    /// <summary>
    /// Gets the logical path used to resolve the artifact.
    /// </summary>
    public string LogicalPath { get; }

    /// <summary>
    /// Gets the optional language-specific version or profile.
    /// </summary>
    public string? Profile { get; }

    /// <summary>
    /// Gets the optional resource binding manifest.
    /// </summary>
    public IReadOnlyList<ShaderBindingEntry>? Bindings { get; }
}
