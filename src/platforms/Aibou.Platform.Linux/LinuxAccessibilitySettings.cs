using System.Globalization;

namespace Aibou.Platform.Linux;

internal sealed class LinuxAccessibilitySettings : IAccessibilitySettings, IDisposable
{
    private const string GtkThemeEnvironmentVariable = "GTK_THEME";
    private const string GtkAnimationsEnvironmentVariable = "GTK_ENABLE_ANIMATIONS";
    private const string XdgConfigHomeEnvironmentVariable = "XDG_CONFIG_HOME";
    private const string TextScaleEnvironmentVariable = "AIBOU_TEXT_SCALE_FACTOR";
    private const string ColorFilterEnvironmentVariable = "AIBOU_COLOR_BLIND_FILTER_MODE";
    private const string GdkDpiScaleEnvironmentVariable = "GDK_DPI_SCALE";
    private const float GtkDpiBaseline = 96.0f * 1024.0f;
    private const float MinimumTextScale = 0.5f;
    private const float MaximumTextScale = 5.0f;
    private readonly IWindow _window;
    private readonly string _configHome;
    private readonly Func<LinuxAccessibilitySnapshot>? _snapshotProvider;
    private readonly FileSystemWatcher? _gtk3Watcher;
    private readonly FileSystemWatcher? _gtk4Watcher;
    private readonly FileSystemWatcher? _aibouWatcher;
    private int _refreshPending;
    private float _textScaleFactor = 1.0f;
    private bool _prefersReducedMotion;
    private bool _highContrast;
    private ColorBlindFilterMode _colorBlindFilterMode;

    public float DpiScale => _window.DpiScale;
    public float TextScaleFactor => _textScaleFactor;
    public bool PrefersReducedMotion => _prefersReducedMotion;
    public bool HighContrast => _highContrast;
    public ColorBlindFilterMode ColorBlindFilterMode => _colorBlindFilterMode;

    internal LinuxAccessibilitySettings(
        IWindow window,
        string? configHome = null,
        Func<LinuxAccessibilitySnapshot>? snapshotProvider = null)
    {
        _window = window;
        _configHome = configHome ?? GetConfigHome();
        _snapshotProvider = snapshotProvider;
        ApplySnapshot(ReadSnapshot());
        _gtk3Watcher = CreateWatcher(Path.Combine(_configHome, "gtk-3.0"), "settings.ini");
        _gtk4Watcher = CreateWatcher(Path.Combine(_configHome, "gtk-4.0"), "settings.ini");
        _aibouWatcher = CreateWatcher(Path.Combine(_configHome, "aibou"), "accessibility.ini");
    }

    public void Dispose()
    {
        _gtk3Watcher?.Dispose();
        _gtk4Watcher?.Dispose();
        _aibouWatcher?.Dispose();
    }

    internal void NotifySettingsChanged() => Interlocked.Exchange(ref _refreshPending, 1);

    internal void PumpPendingRefresh()
    {
        if (Interlocked.Exchange(ref _refreshPending, 0) != 0)
        {
            ApplySnapshot(ReadSnapshot());
        }
    }

    internal static LinuxAccessibilitySnapshot ParseSettings(
        ReadOnlySpan<string> gtk3Lines,
        ReadOnlySpan<string> gtk4Lines,
        ReadOnlySpan<string> applicationLines,
        string? gtkTheme,
        string? gtkAnimations,
        string? textScale,
        string? colorBlindFilterMode,
        string? gdkDpiScale)
    {
        string? fileTheme = null;
        bool? fileAnimationsEnabled = null;
        float? gtkTextScale = null;
        foreach (string line in gtk3Lines)
        {
            ReadSetting(line, ref fileTheme, ref fileAnimationsEnabled, ref gtkTextScale);
        }
        foreach (string line in gtk4Lines)
        {
            ReadSetting(line, ref fileTheme, ref fileAnimationsEnabled, ref gtkTextScale);
        }

        bool? appReducedMotion = null;
        bool? appHighContrast = null;
        float? appTextScale = null;
        string? appColorFilter = null;
        foreach (string line in applicationLines)
        {
            int separator = line.IndexOf('=', StringComparison.Ordinal);
            if (separator <= 0)
            {
                continue;
            }

            string key = line[..separator].Trim();
            string value = line[(separator + 1)..].Trim().Trim('"');
            if (key.Equals("prefers-reduced-motion", StringComparison.OrdinalIgnoreCase))
            {
                appReducedMotion = ParseBoolean(value);
            }
            else if (key.Equals("high-contrast", StringComparison.OrdinalIgnoreCase))
            {
                appHighContrast = ParseBoolean(value);
            }
            else if (key.Equals("text-scale-factor", StringComparison.OrdinalIgnoreCase))
            {
                appTextScale = ParsePositiveFloat(value);
            }
            else if (key.Equals("color-blind-filter-mode", StringComparison.OrdinalIgnoreCase))
            {
                appColorFilter = value;
            }
        }

        bool reducedMotion = appReducedMotion ??
            (ParseBoolean(gtkAnimations) ?? fileAnimationsEnabled) == false;
        bool highContrast = appHighContrast ??
            ((gtkTheme ?? fileTheme)?.Contains("highcontrast", StringComparison.OrdinalIgnoreCase) == true ||
             (gtkTheme ?? fileTheme)?.Contains("high-contrast", StringComparison.OrdinalIgnoreCase) == true);

        float? envTextScale = ParsePositiveFloat(textScale);
        float? envDpiScale = ParsePositiveFloat(gdkDpiScale);
        float resolvedTextScale = envTextScale ?? appTextScale ??
            (gtkTextScale is float gtkScale ? gtkScale * (envDpiScale ?? 1.0f) : 1.0f);
        string? resolvedColorFilter = colorBlindFilterMode ?? appColorFilter;

        return new LinuxAccessibilitySnapshot(
            ClampScale(resolvedTextScale),
            reducedMotion,
            highContrast,
            ParseColorBlindFilter(resolvedColorFilter));
    }

    internal static ColorBlindFilterMode ParseColorBlindFilter(string? value)
    {
        if (string.Equals(value, "protanopia", StringComparison.OrdinalIgnoreCase))
        {
            return ColorBlindFilterMode.Protanopia;
        }
        if (string.Equals(value, "deuteranopia", StringComparison.OrdinalIgnoreCase))
        {
            return ColorBlindFilterMode.Deuteranopia;
        }
        if (string.Equals(value, "tritanopia", StringComparison.OrdinalIgnoreCase))
        {
            return ColorBlindFilterMode.Tritanopia;
        }

        return ColorBlindFilterMode.None;
    }

    private LinuxAccessibilitySnapshot ReadSnapshot()
    {
        if (_snapshotProvider is not null)
        {
            return _snapshotProvider();
        }

        string[] gtk3 = ReadLines(Path.Combine(_configHome, "gtk-3.0", "settings.ini"));
        string[] gtk4 = ReadLines(Path.Combine(_configHome, "gtk-4.0", "settings.ini"));
        string[] app = ReadLines(Path.Combine(_configHome, "aibou", "accessibility.ini"));
        return ParseSettings(
            gtk3,
            gtk4,
            app,
            Environment.GetEnvironmentVariable(GtkThemeEnvironmentVariable),
            Environment.GetEnvironmentVariable(GtkAnimationsEnvironmentVariable),
            Environment.GetEnvironmentVariable(TextScaleEnvironmentVariable),
            Environment.GetEnvironmentVariable(ColorFilterEnvironmentVariable),
            Environment.GetEnvironmentVariable(GdkDpiScaleEnvironmentVariable));
    }

    private void ApplySnapshot(LinuxAccessibilitySnapshot snapshot)
    {
        _textScaleFactor = snapshot.TextScaleFactor;
        _prefersReducedMotion = snapshot.PrefersReducedMotion;
        _highContrast = snapshot.HighContrast;
        _colorBlindFilterMode = snapshot.ColorBlindFilterMode;
    }

    private static string GetConfigHome()
    {
        string? configuredPath = Environment.GetEnvironmentVariable(XdgConfigHomeEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(configuredPath) && Path.IsPathRooted(configuredPath))
        {
            return configuredPath;
        }

        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
    }

    private FileSystemWatcher? CreateWatcher(string directory, string filter)
    {
        if (!Directory.Exists(directory))
        {
            return null;
        }

        try
        {
            var watcher = new FileSystemWatcher(directory, filter)
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.CreationTime
            };
            watcher.Changed += OnSettingsChanged;
            watcher.Created += OnSettingsChanged;
            watcher.Renamed += OnSettingsChanged;
            watcher.EnableRaisingEvents = true;
            return watcher;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void OnSettingsChanged(object sender, FileSystemEventArgs args) => NotifySettingsChanged();

    private static string[] ReadLines(string path)
    {
        try
        {
            return File.ReadAllLines(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static void ReadSetting(string line, ref string? theme, ref bool? animationsEnabled, ref float? textScale)
    {
        int separator = line.IndexOf('=', StringComparison.Ordinal);
        if (separator <= 0)
        {
            return;
        }

        string name = line[..separator].Trim();
        string value = line[(separator + 1)..].Trim().Trim('"');
        if (name.Equals("gtk-theme-name", StringComparison.OrdinalIgnoreCase))
        {
            theme = value;
        }
        else if (name.Equals("gtk-enable-animations", StringComparison.OrdinalIgnoreCase))
        {
            animationsEnabled = ParseBoolean(value);
        }
        else if (name.Equals("gtk-xft-dpi", StringComparison.OrdinalIgnoreCase) &&
                 int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int xftDpi))
        {
            textScale = xftDpi / GtkDpiBaseline;
        }
    }

    private static bool? ParseBoolean(string? value)
    {
        if (string.Equals(value?.Trim(), "true", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(value?.Trim(), "yes", StringComparison.OrdinalIgnoreCase) ||
            value?.Trim() == "1")
        {
            return true;
        }
        if (string.Equals(value?.Trim(), "false", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(value?.Trim(), "no", StringComparison.OrdinalIgnoreCase) ||
            value?.Trim() == "0")
        {
            return false;
        }

        return null;
    }

    private static float? ParsePositiveFloat(string? value)
        => float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed) &&
            float.IsFinite(parsed) && parsed > 0
            ? parsed
            : null;

    private static float ClampScale(float scale) => Math.Clamp(scale, MinimumTextScale, MaximumTextScale);
}
