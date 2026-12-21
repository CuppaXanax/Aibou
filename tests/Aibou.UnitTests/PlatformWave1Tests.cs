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
        using IAibouHost host = AibouHostBuilder.Create()
            .UseWebPlatform()
            .Build();
        IAccessibilitySettings settings = host.Services.GetRequiredService<IAccessibilitySettings>();

        AllocationGate.AssertZeroAllocation(() =>
        {
            _ = settings.PrefersReducedMotion;
            _ = settings.PrefersHighContrast;
            _ = settings.UsesForcedColors;
            _ = settings.PrefersInvertedColors;
            _ = settings.PrefersReducedTransparency;
        });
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
}
