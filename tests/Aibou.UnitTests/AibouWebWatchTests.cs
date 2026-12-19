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
        Assert.Equal("<html>" + script, WebServer.InjectReloadScript("<html>"));
        string injected = html.Replace("</body>", script + "</body>", StringComparison.Ordinal);
        Assert.Equal(injected, WebServer.InjectReloadScript(injected));
        const string alternateScript = "<html><SCRIPT defer SRC='/_AIBOU/reload.js'></SCRIPT>";
        Assert.Equal(alternateScript, WebServer.InjectReloadScript(alternateScript));
    }

    [Fact]
    public void FormatEvent_EmitsEachDataLineSeparately()
    {
        Assert.Equal(
            "event: build-error\ndata: first\ndata: second\n\n",
            WebServer.FormatEvent("build-error", "first\r\nsecond"));
    }

    [Fact]
    public void StaticWebAssetsManifest_ResolvesAssetsPatternsAndRejectsTraversal()
    {
        string fixtureRoot = Path.Combine(Path.GetTempPath(), "AibouWebWatchTests", Guid.NewGuid().ToString("N"));
        string webRoot = Path.Combine(fixtureRoot, "wwwroot");
        string frameworkRoot = Path.Combine(fixtureRoot, "obj", "wasm");
        Directory.CreateDirectory(Path.Combine(webRoot, "Assets"));
        Directory.CreateDirectory(frameworkRoot);
        string indexPath = Path.Combine(webRoot, "index.html");
        string frameworkAssetPath = Path.Combine(frameworkRoot, "x.wasm");
        string fallbackPath = Path.Combine(webRoot, "Assets", "fallback.js");
        string singlePatternPath = Path.Combine(webRoot, "single.js");
        string outsidePath = Path.Combine(fixtureRoot, "x");
        File.WriteAllText(indexPath, "<html></html>");
        File.WriteAllText(frameworkAssetPath, "wasm");
        File.WriteAllText(fallbackPath, "fallback");
        File.WriteAllText(singlePatternPath, "single");
        File.WriteAllText(outsidePath, "outside");

        string manifestPath = Path.Combine(fixtureRoot, "Web.staticwebassets.runtime.json");
        string manifestJson = """
            {
              "ContentRoots": [__WEBROOT__, __FRAMEWORKROOT__],
              "Root": {
                "Children": {
                  "index.html": {
                    "Children": null,
                    "Asset": { "ContentRootIndex": 0, "SubPath": "index.html" },
                    "Patterns": null
                  },
                  "_framework": {
                    "Children": {
                      "x.wasm": {
                        "Children": null,
                        "Asset": { "ContentRootIndex": 1, "SubPath": "x.wasm" },
                        "Patterns": null
                      }
                    },
                    "Asset": null,
                    "Patterns": null
                  },
                  "_single": {
                    "Children": null,
                    "Asset": null,
                    "Patterns": [
                      { "ContentRootIndex": 0, "Pattern": "*", "Depth": 1 }
                    ]
                  }
                },
                "Asset": null,
                "Patterns": [
                  { "ContentRootIndex": 0, "Pattern": "**", "Depth": 0 }
                ]
              }
            }
            """
            .Replace("__WEBROOT__", QuoteJson(webRoot), StringComparison.Ordinal)
            .Replace("__FRAMEWORKROOT__", QuoteJson(frameworkRoot), StringComparison.Ordinal);
        File.WriteAllText(manifestPath, manifestJson);

        try
        {
            StaticWebAssetsManifest manifest = StaticWebAssetsManifest.Load(manifestPath);

            Assert.True(manifest.TryResolve("index.html", out string resolvedIndex));
            Assert.Equal(indexPath, resolvedIndex);
            Assert.True(manifest.TryResolve("_framework/x.wasm", out string resolvedFrameworkAsset));
            Assert.Equal(frameworkAssetPath, resolvedFrameworkAsset);
            Assert.True(manifest.TryResolve("Assets/fallback.js", out string resolvedFallback));
            Assert.Equal(fallbackPath, resolvedFallback);
            Assert.True(manifest.TryResolve("_single/single.js", out string resolvedSinglePattern));
            Assert.Equal(singlePatternPath, resolvedSinglePattern);
            Assert.False(manifest.TryResolve("../x", out _));
            Assert.False(manifest.TryResolve("Assets/missing.js", out _));
        }
        finally
        {
            Directory.Delete(fixtureRoot, recursive: true);
        }
    }

    private static string QuoteJson(string value) =>
        "\"" + value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
}
