using System.Collections.Frozen;

namespace Aibou.Core.Localization;

/// <summary>
/// Represents an immutable culture-keyed table of localized string entries.
/// </summary>
public sealed class StringTable
{
    private readonly FrozenDictionary<string, string> _entries;

    /// <summary>
    /// Initializes a new instance of the <see cref="StringTable"/> class.
    /// </summary>
    /// <param name="cultureName">The BCP-47 culture or language tag (for example, <c>"en"</c> or <c>"ja-JP"</c>).</param>
    /// <param name="entries">The key-to-localized-string mappings to copy into the immutable table.</param>
    /// <exception cref="ArgumentException">Thrown when <paramref name="cultureName"/> is null, empty, or whitespace.</exception>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="entries"/> is null.</exception>
    public StringTable(string cultureName, IReadOnlyDictionary<string, string> entries)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cultureName);
        ArgumentNullException.ThrowIfNull(entries);

        CultureName = cultureName;
        _entries = entries.ToFrozenDictionary(StringComparer.Ordinal);
    }

    /// <summary>
    /// Gets the culture or language name associated with this string table.
    /// </summary>
    public string CultureName { get; }

    /// <summary>
    /// Gets the read-only dictionary of localized entries in this table.
    /// </summary>
    public IReadOnlyDictionary<string, string> Entries => _entries;

    /// <summary>
    /// Attempts to retrieve the localized string associated with <paramref name="key"/>.
    /// </summary>
    /// <param name="key">The localization key to look up.</param>
    /// <param name="value">When this method returns <see langword="true"/>, contains the localized string; otherwise, <see cref="string.Empty"/>.</param>
    /// <returns><see langword="true"/> if <paramref name="key"/> was found; otherwise, <see langword="false"/>.</returns>
    public bool TryGet(string key, out string value)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (_entries.TryGetValue(key, out string? found))
        {
            value = found;
            return true;
        }

        value = string.Empty;
        return false;
    }
}
