using System;
using System.Collections.Generic;
using System.Linq;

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
    /// <param name="fingerprint">The deterministic generator-computed artifact fingerprint.</param>
    /// <param name="entryIds">The stable shader entries implemented by this artifact.</param>
    public GeneratedShaderArtifact(
        ShaderLanguage language,
        string source,
        string logicalPath,
        string? profile = null,
        IReadOnlyList<ShaderBindingEntry>? bindings = null,
        string? fingerprint = null,
        IReadOnlyList<string>? entryIds = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(logicalPath);
        Language = language;
        Source = source;
        LogicalPath = logicalPath;
        Profile = profile;
        Bindings = bindings;
        Fingerprint = fingerprint;
        EntryIds = entryIds is null ? Array.Empty<string>() : Array.AsReadOnly(entryIds.ToArray());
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

    /// <summary>
    /// Gets the generator-computed, deterministic fingerprint for this representation.
    /// </summary>
    /// <remarks>The fingerprint is precomputed so packaged consumers do not need to hash source text.</remarks>
    public string? Fingerprint { get; }

    /// <summary>Gets the stable shader entry identities implemented by this representation.</summary>
    public IReadOnlyList<string> EntryIds { get; }
}
