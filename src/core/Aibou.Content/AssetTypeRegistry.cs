using System.Diagnostics.CodeAnalysis;
using Aibou.Core.Reload;

namespace Aibou.Content;

/// <summary>
/// Central registry mapping file extensions and compound authoring suffixes (such as <c>.aiboulvl.json</c>)
/// to <see cref="AssetTypeDescriptor"/> entries using longest-suffix-first resolution so compound suffixes
/// always take precedence over generic extensions regardless of registration order.
/// </summary>
public sealed class AssetTypeRegistry
{
    private readonly record struct SuffixEntry(string Suffix, AssetTypeDescriptor Descriptor);

    private readonly object _gate = new();
    private readonly List<AssetTypeDescriptor> _descriptors = [];
    private volatile SuffixEntry[] _sortedEntries = [];

    /// <summary>
    /// Gets the shared default registry pre-populated with built-in engine asset types.
    /// </summary>
    public static AssetTypeRegistry Default { get; } = CreateDefault();

    /// <summary>
    /// Creates a new <see cref="AssetTypeRegistry"/> pre-populated with the built-in engine asset types
    /// (textures, levels, materials, models, and audio).
    /// </summary>
    public static AssetTypeRegistry CreateDefault()
    {
        return new AssetTypeRegistry()
            .Register(new AssetTypeDescriptor(
                "texture",
                AssetKind.Texture,
                [".png", ".jpg", ".jpeg", ".tga", ".bmp", ".ktx2"],
                cookedExtension: ".ktx2"))
            .Register(new AssetTypeDescriptor("level", AssetKind.Level, [".aiboulvl.json", ".aiboulvl"], cookedExtension: ".aiboulvl"))
            .Register(new AssetTypeDescriptor("material", AssetKind.Material, [".aiboumat", ".json"]))
            .Register(new AssetTypeDescriptor(
                "model",
                AssetKind.Model,
                [".glb", ".gltf", ".vrm", ".vrma", ".pmx", ".aiboubin"],
                cookedExtension: ".aiboubin"))
            .Register(new AssetTypeDescriptor(
                "audio",
                AssetKind.Audio,
                [".wav", ".ogg", ".opus"],
                cookedExtension: ".opus"));
    }

    /// <summary>
    /// Gets a snapshot of all registered <see cref="AssetTypeDescriptor"/> entries.
    /// </summary>
    public IReadOnlyList<AssetTypeDescriptor> RegisteredTypes
    {
        get
        {
            lock (_gate)
            {
                return [.. _descriptors];
            }
        }
    }

    /// <summary>
    /// Registers (or replaces by <see cref="AssetTypeDescriptor.TypeKey"/>) an asset type descriptor and updates
    /// the longest-suffix-first lookup table.
    /// </summary>
    /// <param name="descriptor">The descriptor to register.</param>
    /// <returns>This <see cref="AssetTypeRegistry"/> for fluent chaining.</returns>
    public AssetTypeRegistry Register(AssetTypeDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);

        lock (_gate)
        {
            int existingIdx = _descriptors.FindIndex(d => string.Equals(d.TypeKey, descriptor.TypeKey, StringComparison.OrdinalIgnoreCase));
            if (existingIdx >= 0)
            {
                _descriptors[existingIdx] = descriptor;
            }
            else
            {
                _descriptors.Add(descriptor);
            }

            var entries = new List<SuffixEntry>();
            for (int i = 0; i < _descriptors.Count; i++)
            {
                AssetTypeDescriptor desc = _descriptors[i];
                for (int e = 0; e < desc.Extensions.Count; e++)
                {
                    string suffix = desc.Extensions[e];
                    int dupIdx = entries.FindIndex(x => string.Equals(x.Suffix, suffix, StringComparison.OrdinalIgnoreCase));
                    if (dupIdx >= 0)
                    {
                        entries[dupIdx] = new SuffixEntry(suffix, desc);
                    }
                    else
                    {
                        entries.Add(new SuffixEntry(suffix, desc));
                    }
                }
            }

            // Sort longest suffix first so compound suffixes like ".aiboulvl.json" always beat ".json".
            entries.Sort(static (a, b) =>
            {
                int lenCmp = b.Suffix.Length.CompareTo(a.Suffix.Length);
                return lenCmp != 0 ? lenCmp : string.Compare(a.Suffix, b.Suffix, StringComparison.OrdinalIgnoreCase);
            });

            _sortedEntries = [.. entries];
        }

        return this;
    }

    /// <summary>
    /// Resolves the most specific <see cref="AssetTypeDescriptor"/> matching <paramref name="pathOrUri"/> using longest-suffix-first matching.
    /// </summary>
    public bool TryResolve(string? pathOrUri, [NotNullWhen(true)] out AssetTypeDescriptor? descriptor)
    {
        if (string.IsNullOrWhiteSpace(pathOrUri))
        {
            descriptor = null;
            return false;
        }

        ReadOnlySpan<char> span = pathOrUri.AsSpan().Trim();
        SuffixEntry[] entries = _sortedEntries;
        for (int i = 0; i < entries.Length; i++)
        {
            if (span.EndsWith(entries[i].Suffix.AsSpan(), StringComparison.OrdinalIgnoreCase))
            {
                descriptor = entries[i].Descriptor;
                return true;
            }
        }

        descriptor = null;
        return false;
    }

    /// <summary>
    /// Infers the <see cref="AssetKind"/> for <paramref name="pathOrUri"/> from the registered descriptors,
    /// returning <see cref="AssetKind.None"/> if unrecognized.
    /// </summary>
    public AssetKind InferAssetKind(string? pathOrUri) =>
        TryResolve(pathOrUri, out AssetTypeDescriptor? descriptor) ? descriptor.Kind : AssetKind.None;
}
