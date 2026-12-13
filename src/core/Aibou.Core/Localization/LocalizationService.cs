using System.Collections.Concurrent;
using System.Globalization;

namespace Aibou.Core.Localization;

/// <summary>
/// Thread-safe, allocation-free lookup implementation of <see cref="ILocalizationService"/> supporting live string table replacement.
/// </summary>
public sealed class LocalizationService : ILocalizationService
{
    private readonly ConcurrentDictionary<string, StringTable> _tables = new(StringComparer.OrdinalIgnoreCase);
    private readonly string _fallbackCultureName;
    private volatile CultureInfo _currentCulture;

    /// <summary>
    /// Initializes a new instance of the <see cref="LocalizationService"/> class.
    /// </summary>
    /// <param name="initialCulture">The initial active culture; defaults to English (<c>"en"</c>) when <see langword="null"/>.</param>
    /// <param name="fallbackCultureName">The final fallback culture name consulted before returning the key; defaults to <c>"en"</c>.</param>
    /// <exception cref="ArgumentException">Thrown when <paramref name="fallbackCultureName"/> is null, empty, or whitespace.</exception>
    public LocalizationService(CultureInfo? initialCulture = null, string fallbackCultureName = "en")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fallbackCultureName);
        _fallbackCultureName = fallbackCultureName;
        _currentCulture = initialCulture ?? CultureInfo.GetCultureInfo(fallbackCultureName);
    }

    /// <inheritdoc />
    public CultureInfo CurrentCulture
    {
        get => _currentCulture;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            CultureInfo previous = Interlocked.Exchange(ref _currentCulture, value);
            if (!string.Equals(previous.Name, value.Name, StringComparison.OrdinalIgnoreCase))
            {
                CultureChanged?.Invoke(value);
            }
        }
    }

    /// <inheritdoc />
    public event Action<CultureInfo>? CultureChanged;

    /// <inheritdoc />
    public void RegisterTable(StringTable table)
    {
        ArgumentNullException.ThrowIfNull(table);
        _tables[table.CultureName] = table;
    }

    /// <inheritdoc />
    public string Get(string key) => TryGet(key, out string value) ? value : key;

    /// <inheritdoc />
    public bool TryGet(string key, out string value)
    {
        ArgumentNullException.ThrowIfNull(key);
        CultureInfo culture = _currentCulture;

        string name = culture.Name;
        if (name.Length > 0 && _tables.TryGetValue(name, out StringTable? exactTable) && exactTable.TryGet(key, out value))
        {
            return true;
        }

        string twoLetter = culture.TwoLetterISOLanguageName;
        if (twoLetter.Length > 0 &&
            !string.Equals(twoLetter, name, StringComparison.OrdinalIgnoreCase) &&
            _tables.TryGetValue(twoLetter, out StringTable? languageTable) &&
            languageTable.TryGet(key, out value))
        {
            return true;
        }

        if (!string.Equals(_fallbackCultureName, name, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(_fallbackCultureName, twoLetter, StringComparison.OrdinalIgnoreCase) &&
            _tables.TryGetValue(_fallbackCultureName, out StringTable? fallbackTable) &&
            fallbackTable.TryGet(key, out value))
        {
            return true;
        }

        value = string.Empty;
        return false;
    }

    /// <inheritdoc />
    public string Format(string key, params ReadOnlySpan<object?> args)
    {
        string pattern = Get(key);
        return args.IsEmpty ? pattern : string.Format(_currentCulture, pattern, args);
    }
}
