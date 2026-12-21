using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Aibou.Platform.Windows;

internal sealed class WindowsAccessibilitySettings : IAccessibilitySettings
{
    private const uint SpiGetHighContrast = 0x0042;
    private const uint SpiGetClientAreaAnimation = 0x1042;
    private const uint HighContrastOn = 0x00000001;
    private readonly IWindow _window;
    private float _textScaleFactor = 1.0f;
    private bool _prefersReducedMotion;
    private bool _highContrast;
    private ColorBlindFilterMode _colorBlindFilterMode;

    internal WindowsAccessibilitySettings(IWindow window)
    {
        _window = window;
        Refresh();
    }

    public float DpiScale => _window.DpiScale;
    public float TextScaleFactor => _textScaleFactor;
    public bool PrefersReducedMotion => _prefersReducedMotion;
    public bool HighContrast => _highContrast;
    public ColorBlindFilterMode ColorBlindFilterMode => _colorBlindFilterMode;

    internal void Refresh()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        _prefersReducedMotion =
            SystemParametersInfo(SpiGetClientAreaAnimation, 0, out int animationsEnabled, 0) &&
            animationsEnabled == 0;
        _highContrast = GetHighContrast();
        ReadRegistrySettings(out _textScaleFactor, out _colorBlindFilterMode);
    }

    internal static float MapTextScaleFactor(int? percent)
        => percent is >= 100 and <= 500 ? percent.Value / 100.0f : 1.0f;

    internal static ColorBlindFilterMode MapColorBlindFilter(bool active, int? filterType)
        => active
            ? filterType switch
            {
                3 => ColorBlindFilterMode.Deuteranopia,
                4 => ColorBlindFilterMode.Protanopia,
                5 => ColorBlindFilterMode.Tritanopia,
                _ => ColorBlindFilterMode.None
            }
            : ColorBlindFilterMode.None;

    private static bool GetHighContrast()
    {
        var settings = new HighContrastState { Size = (uint)Marshal.SizeOf<HighContrastState>() };
        return SystemParametersInfo(SpiGetHighContrast, settings.Size, ref settings, 0) &&
            (settings.Flags & HighContrastOn) != 0;
    }

    private static void ReadRegistrySettings(out float textScaleFactor, out ColorBlindFilterMode colorBlindFilterMode)
    {
        textScaleFactor = 1.0f;
        colorBlindFilterMode = ColorBlindFilterMode.None;
        try
        {
            using RegistryKey? accessibility = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Accessibility");
            if (accessibility?.GetValue("TextScaleFactor") is int percent)
            {
                textScaleFactor = MapTextScaleFactor(percent);
            }

            using RegistryKey? colorFilters = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\ColorFiltering");
            bool active = colorFilters?.GetValue("Active") is int activeValue && activeValue != 0;
            int? filterType = colorFilters?.GetValue("FilterType") is int type ? type : null;
            colorBlindFilterMode = MapColorBlindFilter(active, filterType);
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            textScaleFactor = 1.0f;
            colorBlindFilterMode = ColorBlindFilterMode.None;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HighContrastState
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
    private static extern bool SystemParametersInfo(uint action, uint parameter, ref HighContrastState value, uint flags);
}
