using Aibou.Core.Reload;

namespace Aibou.Content;

/// <summary>
/// Describes a registered asset type, its associated file extensions (including compound authoring suffixes such as <c>.aiboulvl.json</c>),
/// optional cooked runtime extension, and logical <see cref="AssetKind"/> classification.
/// </summary>
public sealed class AssetTypeDescriptor
{
    private readonly string[] _extensions;

    /// <summary>
    /// Initializes a new instance of the <see cref="AssetTypeDescriptor"/> class.
    /// </summary>
    /// <param name="typeKey">The unique logical key for this asset type (for example, <c>"level"</c>, <c>"texture"</c>, or a custom gameplay type key).</param>
    /// <param name="kind">The engine <see cref="AssetKind"/> category associated with this asset type.</param>
    /// <param name="extensions">One or more file extensions or compound suffixes (with or without leading dot, matched case-insensitively).</param>
    /// <param name="cookedExtension">Optional cooked runtime extension (for example, <c>".aiboulvl"</c>).</param>
    public AssetTypeDescriptor(
        string typeKey,
        AssetKind kind,
        IReadOnlyList<string> extensions,
        string? cookedExtension = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(typeKey);
        ArgumentNullException.ThrowIfNull(extensions);
        if (extensions.Count == 0)
        {
            throw new ArgumentException("At least one file extension must be specified.", nameof(extensions));
        }

        TypeKey = typeKey;
        Kind = kind;
        CookedExtension = string.IsNullOrWhiteSpace(cookedExtension) ? null : NormalizeExtension(cookedExtension);

        _extensions = new string[extensions.Count];
        for (int i = 0; i < extensions.Count; i++)
        {
            _extensions[i] = NormalizeExtension(extensions[i]);
        }
    }

    /// <summary>Gets the unique logical key identifying this asset type.</summary>
    public string TypeKey { get; }

    /// <summary>Gets the logical <see cref="AssetKind"/> category for this asset type.</summary>
    public AssetKind Kind { get; }

    /// <summary>Gets the normalized lowercase dot-prefixed file extensions associated with this asset type.</summary>
    public IReadOnlyList<string> Extensions => _extensions;

    /// <summary>Gets the optional cooked runtime file extension associated with this asset type.</summary>
    public string? CookedExtension { get; }

    internal static string NormalizeExtension(string extension)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(extension);
        ReadOnlySpan<char> trimmed = extension.AsSpan().Trim();
        int prefix = trimmed[0] == '.' ? 0 : 1;
        char[] chars = new char[trimmed.Length + prefix];
        if (prefix == 1)
        {
            chars[0] = '.';
        }

        for (int i = 0; i < trimmed.Length; i++)
        {
            chars[i + prefix] = char.ToLowerInvariant(trimmed[i]);
        }

        return new string(chars);
    }
}
