using Aibou.Tool;
using Xunit;

namespace Aibou.UnitTests;

public sealed class AibouWebWatchTests
{
    [Theory]
    [InlineData("bin")]
    [InlineData("obj")]
    [InlineData("artifacts")]
    [InlineData(".git")]
    public void IsRelevantChange_IgnoresGeneratedAndRepositoryDirectories(string ignoredDirectory)
    {
        string root = Path.Combine(Path.GetTempPath(), "AibouWebWatchTests");
        string path = Path.Combine(root, ignoredDirectory, "Game.cs");

        Assert.False(WebWatch.IsRelevantChange(root, path));
    }

    [Theory]
    [InlineData("Game.cs")]
    [InlineData("Content", "Player.aiboumat")]
    public void IsRelevantChange_AcceptsGameAndContentFiles(params string[] pathParts)
    {
        string root = Path.Combine(Path.GetTempPath(), "AibouWebWatchTests");
        string path = Path.Combine([root, .. pathParts]);

        Assert.True(WebWatch.IsRelevantChange(root, path));
    }

    [Theory]
    [InlineData("Game.cs.tmp")]
    [InlineData("Game.cs.swp")]
    [InlineData("~Game.cs")]
    public void IsRelevantChange_IgnoresTemporaryFiles(string fileName)
    {
        string root = Path.Combine(Path.GetTempPath(), "AibouWebWatchTests");

        Assert.False(WebWatch.IsRelevantChange(root, Path.Combine(root, fileName)));
    }

    [Fact]
    public void InjectReloadScript_InsertsBeforeLastBodyAndIsCaseInsensitive()
    {
        const string html = "<body>one</BODY><body>two</body>";

        string result = WebServer.InjectReloadScript(html);

        Assert.Equal(
            "<body>one</BODY><body>two<script src=\"/_aibou/reload.js\"></script></body>",
            result);
    }

    [Fact]
    public void InjectReloadScript_AppendsWithoutBodyAndDoesNotDuplicate()
    {
        const string html = "<html><body></body></html>";
        const string script = "<script src=\"/_aibou/reload.js\"></script>";

        Assert.Equal("<html><body>" + script + "</body></html>", WebServer.InjectReloadScript(html));
        Assert.Equal(html + script, WebServer.InjectReloadScript("<html>"));
        Assert.Equal(html, WebServer.InjectReloadScript(html.Replace("</body>", script + "</body>", StringComparison.Ordinal)));
        const string alternateScript = "<html><SCRIPT defer SRC='/_AIBOU/reload.js'></SCRIPT>";
        Assert.Equal(alternateScript, WebServer.InjectReloadScript(alternateScript));
    }

    [Fact]
    public void FormatEvent_EmitsEachDataLineSeparately()
    {
        Assert.Equal(
            "event: error\ndata: first\ndata: second\n\n",
            WebServer.FormatEvent("error", "first\r\nsecond"));
    }
}
