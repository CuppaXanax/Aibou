using Aibou.Core.Hosting;
using Aibou.Platform;
using Aibou.Platform.Web;
using Xunit;

namespace Aibou.UnitTests;

public sealed class WebNavigationTests
{
    [Theory]
    [InlineData("settings?tab=graphics#quality", "/settings?tab=graphics#quality")]
    [InlineData("/settings", "/settings")]
    [InlineData("?tab=audio", "/?tab=audio")]
    [InlineData("#help", "/#help")]
    public void NormalizePath_ReturnsApplicationPath(string path, string expected)
    {
        Assert.Equal(expected, WebNavigationService.NormalizePath(path));
    }

    [Theory]
    [InlineData("//attacker.example/route")]
    [InlineData("https://attacker.example/route")]
    [InlineData("javascript:alert(1)")]
    [InlineData(@"folder\route")]
    public void NormalizePath_RejectsExternalOrMalformedPaths(string path)
    {
        Assert.Throws<ArgumentException>(() => WebNavigationService.NormalizePath(path));
    }

    [Fact]
    public void Navigate_NormalizesPathAndForwardsPushAndReplaceChoices()
    {
        var calls = new List<(string Path, bool Replace)>();
        var service = new WebNavigationService((path, replace) => calls.Add((path, replace)), _ => { });

        service.Navigate("profile?tab=security");
        service.Navigate("/settings", replace: true);

        Assert.Equal(new[] { ("/profile?tab=security", false), ("/settings", true) }, calls);
        Assert.Equal("/settings", service.CurrentPath);
    }

    [Fact]
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Interoperability",
        "CA1416:Validate platform compatibility",
        Justification = "This test invokes the platform callback directly without browser APIs.")]
    public void Popstate_UpdatesCurrentPathAndRaisesLocationChanged()
    {
        var service = new WebNavigationService((_, _) => { }, _ => { });
        var changedPaths = new List<string>();
        service.LocationChanged += changedPaths.Add;

        WebPlatformInterop.RegisterNavigationService(service);
        try
        {
            WebPlatformInterop.OnLocationChanged("/library?sort=recent#top");
        }
        finally
        {
            WebPlatformInterop.UnregisterNavigationService(service);
        }

        Assert.Equal("/library?sort=recent#top", service.CurrentPath);
        Assert.Equal(new[] { "/library?sort=recent#top" }, changedPaths);
    }

    [Theory]
    [InlineData("https://example.com/page")]
    [InlineData("http://example.com/page")]
    public void OpenExternalUrl_ForwardsOnlyHttpAndHttps(string url)
    {
        string? openedUrl = null;
        var service = new WebNavigationService((_, _) => { }, value => openedUrl = value);

        service.OpenExternalUrl(url);

        Assert.Equal(url, openedUrl);
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:text/html,<script>alert(1)</script>")]
    [InlineData("file:///secret")]
    [InlineData("/relative/path")]
    public void OpenExternalUrl_RejectsUnsafeOrRelativeSchemes(string url)
    {
        var service = new WebNavigationService((_, _) => { }, _ => { });

        Assert.Throws<ArgumentException>(() => service.OpenExternalUrl(url));
    }

    [Theory]
    [InlineData(PlatformCursor.Default, "default")]
    [InlineData(PlatformCursor.Pointer, "pointer")]
    [InlineData(PlatformCursor.Text, "text")]
    [InlineData(PlatformCursor.Grab, "grab")]
    [InlineData(PlatformCursor.Grabbing, "grabbing")]
    [InlineData(PlatformCursor.Crosshair, "crosshair")]
    [InlineData(PlatformCursor.Wait, "wait")]
    [InlineData(PlatformCursor.None, "none")]
    public void PlatformCursor_MapsToCss(PlatformCursor cursor, string expected)
    {
        Assert.Equal(expected, PlatformCursorCss.ToCssValue(cursor));
    }

    [Fact]
    public void UseWebPlatform_RegistersNavigationService()
    {
        using IAibouHost host = AibouHostBuilder.Create().UseWebPlatform().Build();

        Assert.Same(
            host.Services.GetRequiredService<WebNavigationService>(),
            host.Services.GetRequiredService<IPlatformNavigation>());
    }
}
