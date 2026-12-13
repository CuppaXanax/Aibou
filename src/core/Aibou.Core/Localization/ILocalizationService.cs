using System.Globalization;

namespace Aibou.Core.Localization;

/// <summary>
/// Provides culture-aware localized string lookup, formatting, and live string table registration.
/// </summary>
public interface ILocalizationService
{
    /// <summary>
    /// Gets or sets the active culture used for string lookup and formatting.
    /// </summary>
    CultureInfo CurrentCulture { get; set; }

    /// <summary>
    /// Occurs after <see cref="CurrentCulture"/> changes to a different culture.
    /// </summary>
    event Action<CultureInfo>? CultureChanged;

    /// <summary>
    /// Registers or replaces the <see cref="StringTable"/> for its <see cref="StringTable.CultureName"/>.
    /// </summary>
    /// <param name="table">The string table to register.</param>
    void RegisterTable(StringTable table);

    /// <summary>
    /// Resolves the localized string for <paramref name="key"/> using the active culture fallback chain, or returns <paramref name="key"/> if no entry exists.
    /// </summary>
    /// <param name="key">The localization key to resolve.</param>
    /// <returns>The localized string if found; otherwise, <paramref name="key"/>.</returns>
    string Get(string key);

    /// <summary>
    /// Attempts to resolve the localized string for <paramref name="key"/> using the active culture fallback chain.
    /// </summary>
    /// <param name="key">The localization key to resolve.</param>
    /// <param name="value">When this method returns <see langword="true"/>, contains the localized string; otherwise, <see cref="string.Empty"/>.</param>
    /// <returns><see langword="true"/> if a localized entry was found; otherwise, <see langword="false"/>.</returns>
    bool TryGet(string key, out string value);

    /// <summary>
    /// Resolves the localized format pattern for <paramref name="key"/> and formats it using <see cref="CurrentCulture"/>.
    /// </summary>
    /// <param name="key">The localization key of the composite format pattern.</param>
    /// <param name="args">The format arguments.</param>
    /// <returns>The formatted localized string.</returns>
    string Format(string key, params ReadOnlySpan<object?> args);
}
