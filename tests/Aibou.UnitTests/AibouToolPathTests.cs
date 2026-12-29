using Aibou.Tool;
using System.CommandLine;
using Xunit;

namespace Aibou.UnitTests;

public sealed class AibouToolPathTests
{
    [Fact]
    public void BrowserLaunch_PreservesBrowserIsolationAndDeviceChecks()
    {
        var arguments = CdpBrowser.CreateStartInfo("browser", "profile").ArgumentList;
        Assert.DoesNotContain("--no-sandbox", arguments);
        Assert.DoesNotContain("--disable-site-isolation-trials", arguments);
        Assert.DoesNotContain(arguments, arg => arg.Contains("IsolateOrigins", StringComparison.Ordinal)
            || arg.StartsWith("--enable-unsafe-", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("game.wasm", "application/wasm")]
    [InlineData("content.pak", "application/octet-stream")]
    [InlineData("main.js", "text/javascript; charset=utf-8")]
    [InlineData("assets.dat", "application/octet-stream")]
    [InlineData("symbols.pdb", "application/octet-stream")]
    [InlineData("metadata.json", "application/json")]
    public void GetMimeType_UsesWebHostContentTypes(string path, string expected)
    {
        Assert.Equal(expected, ToolPaths.GetMimeType(path));
    }

    [Fact]
    public void TryResolveUnderRoot_RejectsEncodedTraversalAndAllowsFilesInsideRoot()
    {
        string parent = Path.Combine(AppContext.BaseDirectory, "AibouToolPathTests", Guid.NewGuid().ToString("N"));
        string root = Path.Combine(parent, "wwwroot");
        Directory.CreateDirectory(root);
        string inside = Path.Combine(root, "index.html");
        File.WriteAllText(inside, "");
        try
        {
            Assert.True(ToolPaths.TryResolveUnderRoot(root, "index.html", out string resolved));
            Assert.Equal(inside, resolved);
            Assert.False(ToolPaths.TryResolveUnderRoot(root, "../secret.txt", out _));
            Assert.False(ToolPaths.TryResolveUnderRoot(root, "%2e%2e/secret.txt", out _));
            Assert.False(ToolPaths.TryResolveUnderRoot(root, "%252e%252e/secret.txt", out _));
        }
        finally
        {
            Directory.Delete(parent, recursive: true);
        }
    }

    [Fact]
    public void CommandLine_ParseValidatesServeArguments()
    {
        ParseResult valid = CommandLine.CreateRootCommand().Parse(["serve", "wwwroot", "--port", "8081"]);
        ParseResult isolated = CommandLine.CreateRootCommand().Parse(["serve", "wwwroot", "--cross-origin-isolated"]);
        ParseResult invalid = CommandLine.CreateRootCommand().Parse(["serve", "wwwroot", "--port", "not-a-port"]);

        Assert.Empty(valid.Errors);
        Assert.Empty(isolated.Errors);
        Assert.NotEmpty(invalid.Errors);
    }

    [Fact]
    public void CommandLine_BrowserSmokeAcceptsOnlySupportedModes()
    {
        ParseResult standard = CommandLine.CreateRootCommand().Parse(["browser", "smoke", "wwwroot"]);
        ParseResult production = CommandLine.CreateRootCommand().Parse(
            ["browser", "smoke", "wwwroot", "--mode", "production"]);
        ParseResult threaded = CommandLine.CreateRootCommand().Parse(
            ["browser", "smoke", "wwwroot", "--mode", "threaded"]);
        ParseResult invalid = CommandLine.CreateRootCommand().Parse(
            ["browser", "smoke", "wwwroot", "--mode", "profiling"]);

        Assert.Empty(standard.Errors);
        Assert.Empty(production.Errors);
        Assert.Empty(threaded.Errors);
        Assert.NotEmpty(invalid.Errors);
    }

    [Theory]
    [InlineData("win-x64")]
    [InlineData("win-arm64")]
    [InlineData("linux-x64")]
    [InlineData("linux-arm64")]
    [InlineData("browser-wasm")]
    public void PublishCommand_AcceptsSupportedRids(string rid)
    {
        Assert.True(PublishCommand.IsSupportedRid(rid));
    }

    [Fact]
    public void ResolvePublishedHost_FindsLinuxExtensionlessAppHost()
    {
        string directory = Path.Combine(AppContext.BaseDirectory, "AibouToolPathTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string host = Path.Combine(directory, "Game");
        File.WriteAllText(host, "");
        try
        {
            Assert.Equal(host, PublishCommand.ResolvePublishedHost(directory, "Game", "linux-x64"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void ResolvePublishedHost_FindsWindowsAppHost()
    {
        string directory = Path.Combine(AppContext.BaseDirectory, "AibouToolPathTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string host = Path.Combine(directory, "Game.exe");
        File.WriteAllText(host, "");
        try
        {
            Assert.Equal(host, PublishCommand.ResolvePublishedHost(directory, "Game", "win-x64"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData("linux-x64", false, true, System.Runtime.InteropServices.Architecture.X64, true)]
    [InlineData("linux-x64", true, false, System.Runtime.InteropServices.Architecture.X64, false)]
    [InlineData("win-x64", true, false, System.Runtime.InteropServices.Architecture.X64, true)]
    [InlineData("win-x64", false, true, System.Runtime.InteropServices.Architecture.X64, false)]
    [InlineData("linux-arm64", false, true, System.Runtime.InteropServices.Architecture.X64, false)]
    public void PublishCommand_RunsNativeVerificationOnlyOnMatchingHost(
        string rid,
        bool isWindows,
        bool isLinux,
        System.Runtime.InteropServices.Architecture architecture,
        bool expected)
    {
        Assert.Equal(expected, PublishCommand.IsHostCompatible(rid, isWindows, isLinux, architecture));
    }

    [Theory]
    [InlineData("win-x64", "windows-x64")]
    [InlineData("win-arm64", "windows-arm64")]
    [InlineData("linux-x64", "linux-x64")]
    [InlineData("linux-arm64", "linux-arm64")]
    [InlineData("browser-wasm", "html5")]
    public void ItchDeployment_MapsEachRidToItsChannel(string rid, string channel)
    {
        Assert.Equal(channel, DeployCommand.GetItchChannel(rid));
    }

    [Theory]
    [InlineData("win-x64", true)]
    [InlineData("win-arm64", true)]
    [InlineData("linux-x64", true)]
    [InlineData("linux-arm64", true)]
    [InlineData("browser-wasm", false)]
    public void SteamDeployment_OnlyAcceptsNativeWindowsAndLinuxRids(string rid, bool supported)
    {
        Assert.Equal(supported, DeployCommand.IsSupportedSteamRid(rid));
    }
}
