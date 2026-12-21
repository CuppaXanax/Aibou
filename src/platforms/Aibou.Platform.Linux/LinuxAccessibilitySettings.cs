namespace Aibou.Platform.Linux;

internal sealed class LinuxAccessibilitySettings : IAccessibilitySettings, IDisposable
{
    private bool _prefersReducedMotion;
    private bool _prefersHighContrast;
    private bool _usesForcedColors;
    private bool _prefersInvertedColors;
    private bool _prefersReducedTransparency;
    private readonly FileSystemWatcher? _gtk3Watcher;
    private readonly FileSystemWatcher? _gtk4Watcher;

    public bool PrefersReducedMotion => _prefersReducedMotion;
    public bool PrefersHighContrast => _prefersHighContrast;
    public bool UsesForcedColors => _usesForcedColors;
    public bool PrefersInvertedColors => _prefersInvertedColors;
    public bool PrefersReducedTransparency => _prefersReducedTransparency;

    public event Action<bool>? ReducedMotionChanged;
    public event Action<bool>? HighContrastChanged;
    public event Action<bool>? ForcedColorsChanged;
    public event Action<bool>? InvertedColorsChanged;
    public event Action<bool>? ReducedTransparencyChanged;

    internal LinuxAccessibilitySettings()
    {
        Refresh();
        _gtk3Watcher = CreateWatcher(GetGtkSettingsPaths()[0]);
        _gtk4Watcher = CreateWatcher(GetGtkSettingsPaths()[1]);
    }

    public void Dispose()
    {
        _gtk3Watcher?.Dispose();
        _gtk4Watcher?.Dispose();
    }

    internal void Refresh()
    {
        string? theme = null;
        bool? animationsEnabled = null;

        foreach (string configPath in GetGtkSettingsPaths())
        {
            try
            {
                foreach (string line in File.ReadLines(configPath))
                {
                    ReadSetting(line, ref theme, ref animationsEnabled);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                continue;
            }
        }

        bool highContrast = theme?.Contains("highcontrast", StringComparison.OrdinalIgnoreCase) == true;
        Set(ref _prefersHighContrast, highContrast, HighContrastChanged);
        Set(ref _prefersReducedMotion, animationsEnabled == false, ReducedMotionChanged);
        Set(ref _usesForcedColors, false, ForcedColorsChanged);
        Set(ref _prefersInvertedColors, false, InvertedColorsChanged);
        Set(ref _prefersReducedTransparency, false, ReducedTransparencyChanged);
    }

    private static string[] GetGtkSettingsPaths()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return
        [
            Path.Combine(home, ".config", "gtk-3.0", "settings.ini"),
            Path.Combine(home, ".config", "gtk-4.0", "settings.ini")
        ];
    }

    private FileSystemWatcher? CreateWatcher(string settingsPath)
    {
        string? directory = Path.GetDirectoryName(settingsPath);
        if (directory is null || !Directory.Exists(directory))
        {
            return null;
        }

        try
        {
            var watcher = new FileSystemWatcher(directory, Path.GetFileName(settingsPath))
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

    private void OnSettingsChanged(object sender, FileSystemEventArgs args) => Refresh();

    private static void ReadSetting(string line, ref string? theme, ref bool? animationsEnabled)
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
    }

    private static bool? ParseBoolean(string? value)
    {
        string? normalized = value?.Trim();
        if (normalized is "1" || string.Equals(normalized, "true", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(normalized, "yes", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (normalized is "0" || string.Equals(normalized, "false", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(normalized, "no", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return null;
    }

    private static void Set(ref bool current, bool value, Action<bool>? changed)
    {
        if (current == value)
        {
            return;
        }

        current = value;
        changed?.Invoke(value);
    }
}
