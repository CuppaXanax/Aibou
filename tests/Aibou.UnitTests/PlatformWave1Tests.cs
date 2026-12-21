using System.Diagnostics.CodeAnalysis;
using Aibou.Core.Hosting;
using Aibou.Platform;
using Aibou.Platform.Linux;
using Aibou.Platform.Web;
using Aibou.Platform.Windows;
using Xunit;

namespace Aibou.UnitTests;

[Collection("AllocationGate")]
public sealed class PlatformWave1Tests
{
    [Fact]
    public void WebPlatform_RegistersAccessibilityAndClipboardServicesOnSubsystem()
    {
        using IAibouHost host = AibouHostBuilder.Create()
            .UseWebPlatform()
            .Build();
        IPlatformSubsystem subsystem = host.Services.GetRequiredService<IPlatformSubsystem>();

        Assert.Same(subsystem.AccessibilitySettings, host.Services.GetRequiredService<IAccessibilitySettings>());
        Assert.Same(subsystem.Clipboard, host.Services.GetRequiredService<IClipboard>());
        Assert.Same(subsystem, host.Services.GetRequiredService<WebPlatformSubsystem>());
    }

    [Fact]
    public void WindowlessNativePlatforms_RegisterAccessibilityAndClipboardServices()
    {
        if (OperatingSystem.IsWindowsVersionAtLeast(10))
        {
            using IAibouHost windowsHost = CreateVerifyHost().UseWindowsPlatform().Build();
            IPlatformSubsystem windows = windowsHost.Services.GetRequiredService<IPlatformSubsystem>();
            Assert.Same(windows.AccessibilitySettings, windowsHost.Services.GetRequiredService<IAccessibilitySettings>());
            Assert.Same(windows.Clipboard, windowsHost.Services.GetRequiredService<IClipboard>());
        }

        using IAibouHost linuxHost = CreateVerifyHost().UseLinuxPlatform().Build();
        IPlatformSubsystem linux = linuxHost.Services.GetRequiredService<IPlatformSubsystem>();
        Assert.Same(linux.AccessibilitySettings, linuxHost.Services.GetRequiredService<IAccessibilitySettings>());
        Assert.Same(linux.Clipboard, linuxHost.Services.GetRequiredService<IClipboard>());
    }

    [Fact]
    public void AccessibilityPreferenceReads_AreZeroAllocation()
    {
        using (IAibouHost host = AibouHostBuilder.Create().UseWebPlatform().Build())
        {
            IAccessibilitySettings settings = host.Services.GetRequiredService<IAccessibilitySettings>();
            AllocationGate.AssertZeroAllocation(() => ReadAccessibilitySettings(settings));
        }

        using (IAibouHost host = CreateVerifyHost().UseLinuxPlatform().Build())
        {
            IAccessibilitySettings settings = host.Services.GetRequiredService<IAccessibilitySettings>();
            AllocationGate.AssertZeroAllocation(() => ReadAccessibilitySettings(settings));
        }

        if (OperatingSystem.IsWindowsVersionAtLeast(10))
        {
            using IAibouHost host = CreateVerifyHost().UseWindowsPlatform().Build();
            IAccessibilitySettings settings = host.Services.GetRequiredService<IAccessibilitySettings>();
            AllocationGate.AssertZeroAllocation(() => ReadAccessibilitySettings(settings));
        }
    }

    [Fact]
    [SuppressMessage(
        "Interoperability",
        "CA1416:Validate platform compatibility",
        Justification = "The Windows mapping helpers are pure and do not call Windows APIs.")]
    public void WindowsAccessibilitySettings_MapsRegistryValuesAndFailuresDeterministically()
    {
        Assert.Equal(1.5f, WindowsAccessibilitySettings.MapTextScaleFactor(150));
        Assert.Equal(1.0f, WindowsAccessibilitySettings.MapTextScaleFactor(null));
        Assert.Equal(1.0f, WindowsAccessibilitySettings.MapTextScaleFactor(0));
        Assert.Equal(ColorBlindFilterMode.Deuteranopia, WindowsAccessibilitySettings.MapColorBlindFilter(true, 3));
        Assert.Equal(ColorBlindFilterMode.Protanopia, WindowsAccessibilitySettings.MapColorBlindFilter(true, 4));
        Assert.Equal(ColorBlindFilterMode.Tritanopia, WindowsAccessibilitySettings.MapColorBlindFilter(true, 5));
        Assert.Equal(ColorBlindFilterMode.None, WindowsAccessibilitySettings.MapColorBlindFilter(false, 3));
        Assert.Equal(ColorBlindFilterMode.None, WindowsAccessibilitySettings.MapColorBlindFilter(true, 99));
    }

    [Fact]
    public void LinuxAccessibilitySettings_MapsGtkAndXdgValuesAndFailuresDeterministically()
    {
        LinuxAccessibilitySnapshot configured = LinuxAccessibilitySettings.ParseSettings(
            ["gtk-enable-animations=true", "gtk-xft-dpi=122880"],
            ["gtk-theme-name=Adwaita"],
            ["prefers-reduced-motion=true", "high-contrast=true", "text-scale-factor=1.5", "color-blind-filter-mode=tritanopia"],
            gtkTheme: null,
            gtkAnimations: null,
            textScale: null,
            colorBlindFilterMode: null,
            gdkDpiScale: null);
        Assert.Equal(1.5f, configured.TextScaleFactor);
        Assert.True(configured.PrefersReducedMotion);
        Assert.True(configured.HighContrast);
        Assert.Equal(ColorBlindFilterMode.Tritanopia, configured.ColorBlindFilterMode);

        LinuxAccessibilitySnapshot defaults = LinuxAccessibilitySettings.ParseSettings(
            [],
            [],
            [],
            gtkTheme: null,
            gtkAnimations: "unrecognized",
            textScale: "invalid",
            colorBlindFilterMode: "invalid",
            gdkDpiScale: "invalid");
        Assert.Equal(1.0f, defaults.TextScaleFactor);
        Assert.False(defaults.PrefersReducedMotion);
        Assert.False(defaults.HighContrast);
        Assert.Equal(ColorBlindFilterMode.None, defaults.ColorBlindFilterMode);
    }

    [Fact]
    public void LinuxSettingsWatcher_MarshalsChangesUntilPlatformPump()
    {
        using IAibouHost host = CreateVerifyHost().UseLinuxPlatform().Build();
        IWindow window = host.Services.GetRequiredService<IWindow>();
        LinuxAccessibilitySnapshot snapshot = new(1.0f, false, false, ColorBlindFilterMode.None);
        using var settings = new LinuxAccessibilitySettings(
            window,
            configHome: "wave1-test-no-config",
            snapshotProvider: () => snapshot);

        snapshot = new LinuxAccessibilitySnapshot(1.75f, true, true, ColorBlindFilterMode.Protanopia);
        settings.NotifySettingsChanged();

        Assert.Equal(1.0f, settings.TextScaleFactor);
        Assert.False(settings.PrefersReducedMotion);
        settings.PumpPendingRefresh();
        Assert.Equal(window.DpiScale, settings.DpiScale);
        Assert.Equal(1.75f, settings.TextScaleFactor);
        Assert.True(settings.PrefersReducedMotion);
        Assert.True(settings.HighContrast);
        Assert.Equal(ColorBlindFilterMode.Protanopia, settings.ColorBlindFilterMode);
    }

    [Fact]
    public void WebAccessibilitySettings_UsesBrowserValuesAndSafeDefaults()
    {
        var settings = new WebAccessibilitySettings();
        settings.Update(2.0f, 1.5f, true, true, (int)ColorBlindFilterMode.Tritanopia);
        Assert.Equal(2.0f, settings.DpiScale);
        Assert.Equal(1.5f, settings.TextScaleFactor);
        Assert.True(settings.PrefersReducedMotion);
        Assert.True(settings.HighContrast);
        Assert.Equal(ColorBlindFilterMode.Tritanopia, settings.ColorBlindFilterMode);

        settings.Update(float.NaN, 0, false, false, 99);
        Assert.Equal(1.0f, settings.DpiScale);
        Assert.Equal(1.0f, settings.TextScaleFactor);
        Assert.False(settings.PrefersReducedMotion);
        Assert.False(settings.HighContrast);
        Assert.Equal(ColorBlindFilterMode.None, settings.ColorBlindFilterMode);
    }

    [Fact]
    public async Task BrowserClipboard_ReportsUnavailableAccessWithoutThrowingOutsideBrowser()
    {
        using IAibouHost host = AibouHostBuilder.Create()
            .UseWebPlatform()
            .Build();
        IClipboard clipboard = host.Services.GetRequiredService<IClipboard>();

        Assert.Null(await clipboard.ReadTextAsync());
        Assert.False(await clipboard.WriteTextAsync("clipboard test"));
    }

    [Fact]
    public async Task WindowlessLinuxClipboard_ReportsUnavailableNativeClipboard()
    {
        using IAibouHost host = CreateVerifyHost()
            .UseLinuxPlatform()
            .Build();
        IClipboard clipboard = host.Services.GetRequiredService<IClipboard>();

        Assert.Null(await clipboard.ReadTextAsync());
        Assert.False(await clipboard.WriteTextAsync("clipboard test"));
    }

    private static AibouHostBuilder CreateVerifyHost()
    {
        var builder = AibouHostBuilder.Create();
        builder.AddSingleton(new AibouRunOptions { Mode = AibouRunMode.Verify });
        return builder;
    }

    private static void ReadAccessibilitySettings(IAccessibilitySettings settings)
    {
        _ = settings.DpiScale;
        _ = settings.TextScaleFactor;
        _ = settings.PrefersReducedMotion;
        _ = settings.HighContrast;
        _ = settings.ColorBlindFilterMode;
    }
}
