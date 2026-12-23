using System.Diagnostics.CodeAnalysis;
using System.Collections.Generic;
using System.Linq;

namespace Aibou.Shaders;

/// <summary>
/// Describes a shader module produced by the Aibou shader generator from a class marked with <see cref="AibouShaderAttribute"/>.
/// </summary>
/// <remarks>
/// Every generated shader class exposes an instance of this type through its <c>Module</c> property. The generated
/// <c>Aibou.Shaders.Generated.GeneratedShaderRegistry</c> class lists the modules of an assembly.
/// </remarks>
public sealed class GeneratedShaderModule
{
    /// <summary>
    /// Initializes a generated shader module.
    /// </summary>
    /// <param name="name">The logical module name.</param>
    /// <param name="artifacts">The generated representations of the module.</param>
    /// <param name="entries">The entry points of the module.</param>
    public GeneratedShaderModule(
        string name,
        IReadOnlyList<GeneratedShaderArtifact> artifacts,
        IReadOnlyList<GeneratedShaderEntry> entries)
        : this(name, artifacts, entries, ShaderFeature.None)
    {
    }

    /// <summary>
    /// Initializes a generated shader module with explicit module-wide feature requirements.
    /// </summary>
    /// <param name="name">The logical module name.</param>
    /// <param name="artifacts">The generated representations of the module.</param>
    /// <param name="entries">The entry points of the module.</param>
    /// <param name="requiredFeatures">The explicit semantic feature requirements of the module.</param>
    public GeneratedShaderModule(
        string name,
        IReadOnlyList<GeneratedShaderArtifact> artifacts,
        IReadOnlyList<GeneratedShaderEntry> entries,
        ShaderFeature requiredFeatures)
        : this(name, artifacts, entries, requiredFeatures, null)
    {
    }

    /// <summary>
    /// Initializes a generated shader module with its stable contract metadata.
    /// </summary>
    /// <param name="name">The logical module name.</param>
    /// <param name="artifacts">The generated representations of the module.</param>
    /// <param name="entries">The entry points of the module.</param>
    /// <param name="requiredFeatures">The explicit semantic feature requirements of the module.</param>
    /// <param name="contract">The versioned contract descriptor, when available.</param>
    public GeneratedShaderModule(
        string name,
        IReadOnlyList<GeneratedShaderArtifact> artifacts,
        IReadOnlyList<GeneratedShaderEntry> entries,
        ShaderFeature requiredFeatures,
        Contracts.ShaderContract? contract)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(artifacts);
        ArgumentNullException.ThrowIfNull(entries);
        Name = name;
        Artifacts = artifacts;
        Entries = entries;
        Contract = contract;
        foreach (GeneratedShaderEntry entry in entries)
        {
            ArgumentNullException.ThrowIfNull(entry);
            requiredFeatures |= entry.RequiredFeatures;
        }

        RequiredFeatures = requiredFeatures;
        ShaderTargets targets = ShaderTargets.None;
        foreach (GeneratedShaderArtifact artifact in artifacts)
        {
            ArgumentNullException.ThrowIfNull(artifact);
            int languageIndex = (int)artifact.Language;
            if ((uint)languageIndex < 31)
            {
                targets |= (ShaderTargets)(1 << languageIndex);
            }
        }

        Targets = targets;
    }

    /// <summary>
    /// Gets the logical module name.
    /// </summary>
    /// <value>The value of <see cref="AibouShaderAttribute.Name"/>, or the class name.</value>
    public string Name { get; }

    /// <summary>
    /// Gets the generated representations of this module.
    /// </summary>
    public IReadOnlyList<GeneratedShaderArtifact> Artifacts { get; }

    /// <summary>
    /// Gets the target flags derived from the languages of the generated artifacts.
    /// </summary>
    public ShaderTargets Targets { get; }

    /// <summary>
    /// Gets the semantic feature requirements of this module, including the requirements of its entry points.
    /// </summary>
    public ShaderFeature RequiredFeatures { get; }

    /// <summary>
    /// Gets the entry points of the module.
    /// </summary>
    public IReadOnlyList<GeneratedShaderEntry> Entries { get; }

    /// <summary>
    /// Gets the versioned stable contract descriptor for this module, if generated.
    /// </summary>
    public Contracts.ShaderContract? Contract { get; }

    /// <summary>
    /// Finds a generated representation by language.
    /// </summary>
    /// <param name="language">The requested language.</param>
    /// <param name="artifact">The matching artifact, or <see langword="null"/> if absent.</param>
    /// <returns><see langword="true"/> if the artifact exists.</returns>
    public bool TryGetArtifact(ShaderLanguage language, [NotNullWhen(true)] out GeneratedShaderArtifact? artifact)
    {
        foreach (GeneratedShaderArtifact candidate in Artifacts)
        {
            if (candidate.Language == language)
            {
                artifact = candidate;
                return true;
            }
        }

        artifact = null;
        return false;
    }

    /// <summary>
    /// Finds a generated representation by language.
    /// </summary>
    /// <param name="language">The requested language.</param>
    /// <returns>The matching artifact, or <see langword="null"/> if absent.</returns>
    public GeneratedShaderArtifact? GetArtifact(ShaderLanguage language) =>
        TryGetArtifact(language, out GeneratedShaderArtifact? artifact) ? artifact : null;

    /// <summary>Selects the first explicitly linked entry implementation supported by the given capabilities.</summary>
    public bool TryResolveEntry(
        Contracts.ShaderEntryReference entry,
        ShaderFeature availableFeatures,
        [NotNullWhen(true)] out GeneratedShaderEntry? selected)
    {
        selected = null;
        if (Contract is null || !string.Equals(entry.ContractAssetId.ToString("D"), Contract.AssetId, StringComparison.Ordinal))
        {
            return false;
        }

        string currentId = entry.EntryId.ToString("D");
        var visited = new HashSet<string>(StringComparer.Ordinal);
        while (visited.Add(currentId))
        {
            GeneratedShaderEntry? candidate = Entries.FirstOrDefault(value =>
                string.Equals(value.AssetId, currentId, StringComparison.Ordinal));
            if (candidate is null || candidate.Stage != entry.Stage)
            {
                return false;
            }

            if ((candidate.RequiredFeatures & availableFeatures) == candidate.RequiredFeatures)
            {
                selected = candidate;
                return true;
            }

            if (string.IsNullOrEmpty(candidate.FallbackEntryId))
            {
                return false;
            }

            currentId = candidate.FallbackEntryId;
        }

        return false;
    }

    /// <summary>Selects an explicit entry implementation and its generated artifact for the target device.</summary>
    public bool TrySelectArtifact(
        ShaderLanguage language,
        Contracts.ShaderEntryReference entry,
        ShaderFeature availableFeatures,
        [NotNullWhen(true)] out GeneratedShaderEntry? selectedEntry,
        [NotNullWhen(true)] out GeneratedShaderArtifact? artifact)
    {
        selectedEntry = null;
        artifact = null;
        if (Contract is null || !string.Equals(entry.ContractAssetId.ToString("D"), Contract.AssetId, StringComparison.Ordinal))
        {
            return false;
        }

        string currentId = entry.EntryId.ToString("D");
        var visited = new HashSet<string>(StringComparer.Ordinal);
        while (visited.Add(currentId))
        {
            GeneratedShaderEntry? candidateEntry = Entries.FirstOrDefault(value =>
                string.Equals(value.AssetId, currentId, StringComparison.Ordinal));
            if (candidateEntry is null || candidateEntry.Stage != entry.Stage)
            {
                return false;
            }

            if ((candidateEntry.RequiredFeatures & availableFeatures) == candidateEntry.RequiredFeatures)
            {
                GeneratedShaderArtifact? selectedArtifact = Artifacts
                    .Where(candidate => candidate.Language == language &&
                                        candidate.EntryIds.Count == 1 &&
                                        candidate.EntryIds.Contains(candidateEntry.AssetId, StringComparer.Ordinal))
                    .FirstOrDefault();
                if (selectedArtifact is not null)
                {
                    selectedEntry = candidateEntry;
                    artifact = selectedArtifact;
                    return true;
                }
            }

            if (string.IsNullOrEmpty(candidateEntry.FallbackEntryId))
            {
                return false;
            }

            currentId = candidateEntry.FallbackEntryId;
        }

        return false;
    }

    /// <summary>
    /// Finds an entry point by name.
    /// </summary>
    /// <param name="name">The entry point name.</param>
    /// <returns>The matching entry point, or <see langword="null"/> if none exists.</returns>
    public GeneratedShaderEntry? FindEntry(string name)
    {
        foreach (var entry in Entries)
        {
            if (string.Equals(entry.Name, name, StringComparison.Ordinal))
            {
                return entry;
            }
        }

        return null;
    }
}
