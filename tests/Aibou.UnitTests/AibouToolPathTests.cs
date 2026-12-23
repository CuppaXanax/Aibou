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
}
