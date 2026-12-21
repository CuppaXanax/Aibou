using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Aibou.Platform.Windows;

internal sealed class WindowsAccessibilitySettings : IAccessibilitySettings
{
    private const uint SpiGetHighContrast = 0x0042;
    private const uint SpiGetClientAreaAnimation = 0x1042;
    private const uint HighContrastOn = 0x00000001;
    private bool _prefersReducedMotion;
    private bool _prefersHighContrast;
    private bool _usesForcedColors;
    private bool _prefersInvertedColors;
    private bool _prefersReducedTransparency;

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

    internal WindowsAccessibilitySettings() => Refresh();

    internal void Refresh()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        bool reducedMotion = SystemParametersInfo(SpiGetClientAreaAnimation, 0, out int animationsEnabled, 0) &&
            animationsEnabled == 0;
        bool highContrast = GetHighContrast();
        bool reducedTransparency = GetReducedTransparency();

        Set(ref _prefersReducedMotion, reducedMotion, ReducedMotionChanged);
        Set(ref _prefersHighContrast, highContrast, HighContrastChanged);
        Set(ref _usesForcedColors, highContrast, ForcedColorsChanged);
        Set(ref _prefersReducedTransparency, reducedTransparency, ReducedTransparencyChanged);
        Set(ref _prefersInvertedColors, false, InvertedColorsChanged);
    }

    private static bool GetHighContrast()
    {
        var settings = new HighContrast { Size = (uint)Marshal.SizeOf<HighContrast>() };
        return SystemParametersInfo(SpiGetHighContrast, settings.Size, ref settings, 0) &&
            (settings.Flags & HighContrastOn) != 0;
    }

    private static bool GetReducedTransparency()
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("EnableTransparency") is int enabled && enabled == 0;
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return false;
        }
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

    [StructLayout(LayoutKind.Sequential)]
    private struct HighContrast
    {
        internal uint Size;
        internal uint Flags;
        internal nint DefaultScheme;
    }

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint action, uint parameter, out int value, uint flags);

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint action, uint parameter, ref HighContrast value, uint flags);
}
