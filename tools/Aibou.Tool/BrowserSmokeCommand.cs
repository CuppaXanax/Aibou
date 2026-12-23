using System.Collections.Concurrent;
using System.CommandLine;
using System.Net;
using System.Text;
using System.Text.Json;

namespace Aibou.Tool;

internal enum BrowserSmokeMode
{
    Standard,
    Production,
    Threaded
}

internal static class BrowserSmokeCommand
{
    private const int FrameTimeoutSeconds = 60;
    // Same-site, distinct origins keep page-level Fetch interception working with site isolation.
    private const string HostName = "host.aibou.test";
    private const string GameName = "game.aibou.test";
    private const string HostUrl = "https://" + HostName + "/";
    private const string GameOrigin = "https://" + GameName;
    private const string UploadPath = "/upload/";
    private const string GameUrl = GameOrigin + UploadPath;

    public static Command Create()
    {
        Command browser = new("browser", "Run browser diagnostics.");
        Command smoke = new("smoke", "Run a strict browser smoke check against a published wwwroot.");
        Argument<string> directory = new("web-output-directory");
        Option<string> mode = new("--mode")
        {
            DefaultValueFactory = _ => "standard",
            Description = "Smoke mode: standard, production, or threaded."
        };
        mode.AcceptOnlyFromAmong("standard", "production", "threaded");
        smoke.Arguments.Add(directory);
        smoke.Options.Add(mode);
        smoke.SetAction(async (parseResult, _) =>
        {
            BrowserSmokeMode smokeMode = parseResult.GetValue(mode)?.ToLowerInvariant() switch
            {
                "production" => BrowserSmokeMode.Production,
                "threaded" => BrowserSmokeMode.Threaded,
                _ => BrowserSmokeMode.Standard
            };
            await RunAsync(Path.GetFullPath(parseResult.GetValue(directory)!), smokeMode);
        });
        browser.Subcommands.Add(smoke);
        return browser;
    }

    internal static async Task RunAsync(string root, BrowserSmokeMode mode = BrowserSmokeMode.Standard)
    {
        if (!Directory.Exists(root))
        {
            throw new DirectoryNotFoundException($"Published web output directory '{root}' was not found.");
        }
        if (!File.Exists(Path.Combine(root, "index.html")))
        {
            throw new FileNotFoundException($"Published web output '{root}' must contain index.html.");
        }

        await using CdpBrowser browser = await CdpBrowser.LaunchAsync();
        CdpSession session = browser.Session;
        ConcurrentQueue<string> errors = new();
        int packageRequested = 0;
        session.SetEventHandler(async @event =>
        {
            if (@event.Method == "Fetch.requestPaused")
            {
                await FulfillBrowserRequestAsync(
                    session,
                    root,
                    @event.Parameters,
                    errors,
                    () => Interlocked.Exchange(ref packageRequested, 1),
                    mode == BrowserSmokeMode.Threaded);
            }
            else if (@event.Method == "Runtime.exceptionThrown")
            {
                errors.Enqueue(GetExceptionMessage(@event.Parameters.GetProperty("exceptionDetails")));
            }
            else if (@event.Method == "Runtime.consoleAPICalled" &&
                     @event.Parameters.TryGetProperty("type", out JsonElement type) &&
                     type.GetString() == "error")
            {
                errors.Enqueue(GetConsoleMessage(@event.Parameters));
            }
        });
        await session.SendAsync("Page.enable", new CdpEmptyParameters(), CdpJsonContext.Default.CdpEmptyParameters);
        await session.SendAsync("Runtime.enable", new CdpEmptyParameters(), CdpJsonContext.Default.CdpEmptyParameters);
        await session.SendAsync(
            "Fetch.enable",
            new CdpFetchEnableParameters(
            [
                new CdpFetchPattern(HostUrl + "*"),
                new CdpFetchPattern(GameOrigin + "/*")
            ]),
            CdpJsonContext.Default.CdpFetchEnableParameters);
        await session.SendAsync(
            "Page.navigate",
            new CdpNavigateParameters(HostUrl),
            CdpJsonContext.Default.CdpNavigateParameters);

        CdpFrameTreeResponse frameTree = await WaitForFrameAsync(session, static frame =>
            frame.Url.StartsWith(GameUrl, StringComparison.Ordinal));
        CdpFrame gameFrame = FindFrame(frameTree.FrameTree, static frame =>
            frame.Url.StartsWith(GameUrl, StringComparison.Ordinal))
            ?? throw new InvalidOperationException("The browser smoke host did not create its game frame.");
        int gameContext = await CreateContextAsync(session, gameFrame.Id, "AibouGame");
        int hostContext = await CreateContextAsync(session, frameTree.FrameTree.Frame.Id, "AibouHost");
        string status = "Loading";
        DateTimeOffset startupDeadline = DateTimeOffset.UtcNow.AddSeconds(FrameTimeoutSeconds);
        while (status.Contains("Loading", StringComparison.OrdinalIgnoreCase))
        {
            if (DateTimeOffset.UtcNow >= startupDeadline)
            {
                throw new TimeoutException($"Browser starter still loading after {FrameTimeoutSeconds} seconds: {status}");
            }
            await Task.Delay(CdpBrowser.SettleMilliseconds);
            JsonElement currentStatus = await EvaluateAsync(
                session,
                gameContext,
                "document.querySelector('#status')?.textContent ?? 'missing'");
            status = currentStatus.GetString() ?? "missing";
        }
        if (!string.IsNullOrWhiteSpace(status))
        {
            string detail = errors.IsEmpty ? string.Empty : $"{Environment.NewLine}{string.Join(Environment.NewLine, errors)}";
            throw new InvalidOperationException($"Browser starter failed: {status}{detail}");
        }

        if (mode == BrowserSmokeMode.Production)
        {
            await VerifyProductionRasterAsync(session, gameContext, hostContext);
        }
        else
        {
            if (mode == BrowserSmokeMode.Threaded)
            {
                JsonElement hostIsolation = await EvaluateAsync(session, hostContext, "crossOriginIsolated");
                JsonElement gameIsolation = await EvaluateAsync(session, gameContext, "crossOriginIsolated");
                if (!hostIsolation.GetBoolean() || !gameIsolation.GetBoolean())
                {
                    throw new InvalidOperationException("Threaded browser smoke requires cross-origin isolation in the host and game frame.");
                }
                JsonElement workerSmoke = await EvaluateAsync(
                    session,
                    gameContext,
                    "document.documentElement.dataset.aibouThreadSmokePassed === 'true'");
                if (!workerSmoke.GetBoolean())
                {
                    JsonElement probe = await EvaluateAsync(
                        session,
                        gameContext,
                        "document.documentElement.dataset.aibouThreadSmokeProbe ?? 'no probe result'");
                    throw new InvalidOperationException(
                        $"Threaded browser smoke did not observe Task.Run executing on a separate managed worker thread ({probe.GetString()}). Publish with -p:AibouThreadSmoke=true.");
                }
            }
            await VerifyStartupInputAndResizeAsync(session, gameContext, hostContext, packageRequested);
        }

        if (!errors.IsEmpty)
        {
            throw new InvalidOperationException("Browser smoke failed: " + string.Join(Environment.NewLine, errors));
        }
        Console.WriteLine(mode switch
        {
            BrowserSmokeMode.Production => "Browser production smoke passed.",
            BrowserSmokeMode.Threaded => "Browser threaded smoke passed.",
            _ => "Browser strict smoke passed."
        });
    }

    private static async Task VerifyProductionRasterAsync(
        CdpSession session,
        int gameContext,
        int hostContext)
    {
        JsonElement hostIsolation = await EvaluateAsync(session, hostContext, "crossOriginIsolated");
        JsonElement gameIsolation = await EvaluateAsync(session, gameContext, "crossOriginIsolated");
        if (hostIsolation.GetBoolean() || gameIsolation.GetBoolean())
        {
            throw new InvalidOperationException("Production browser smoke requires a non-isolated host and game iframe.");
        }

        JsonElement distinctBytes = await EvaluateAsync(
            session,
            gameContext,
            "(() => { const canvas = document.querySelector('canvas'); const context = canvas?.getContext('2d'); return context ? new Set(context.getImageData(0, 0, 96, 64).data).size : 0; })()");
        int byteValues = distinctBytes.GetInt32();
        if (byteValues < 6)
        {
            throw new InvalidOperationException(
                $"Browser production raster had {byteValues} distinct byte values; expected at least 6 in the 96x64 canvas readback.");
        }
    }

    private static async Task VerifyStartupInputAndResizeAsync(
        CdpSession session,
        int gameContext,
        int hostContext,
        int packageRequested)
    {
        JsonElement iframeResult = await EvaluateAsync(
            session,
            hostContext,
            "JSON.stringify((() => { const r = document.querySelector('iframe').getBoundingClientRect(); return [r.x, r.y]; })())");
        JsonElement canvasResult = await EvaluateAsync(
            session,
            gameContext,
            "JSON.stringify((() => { const r = document.querySelector('#game').getBoundingClientRect(); return [r.x, r.y, r.width, r.height]; })())");
        double[] iframe = GetNumberArray(iframeResult);
        double[] canvas = GetNumberArray(canvasResult);
        double x = iframe[0] + 2 + canvas[0] + canvas[2] / 2;
        double y = iframe[1] + 2 + canvas[1] + canvas[3] / 2;
        await session.SendAsync(
            "Input.dispatchMouseEvent",
            new CdpMouseParameters("mousePressed", x, y, "left", 1),
            CdpJsonContext.Default.CdpMouseParameters);
        await session.SendAsync(
            "Input.dispatchMouseEvent",
            new CdpMouseParameters("mouseReleased", x, y, "left", 1),
            CdpJsonContext.Default.CdpMouseParameters);
        await session.SendAsync(
            "Input.dispatchKeyEvent",
            new CdpKeyParameters("keyDown", " ", "Space", 32),
            CdpJsonContext.Default.CdpKeyParameters);
        await session.SendAsync(
            "Input.dispatchKeyEvent",
            new CdpKeyParameters("keyUp", " ", "Space", 32),
            CdpJsonContext.Default.CdpKeyParameters);
        _ = await EvaluateAsync(session, hostContext, "document.querySelector('iframe').width = '640'");
        _ = await EvaluateAsync(
            session,
            gameContext,
            "new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(() => resolve(true))))");
        JsonElement sizeResult = await EvaluateAsync(
            session,
            gameContext,
            "JSON.stringify([document.querySelector('#game').width, document.querySelector('#game').height])");
        int[] canvasSize = GetIntegerArray(sizeResult);
        if (canvasSize.Length != 2 || canvasSize[0] != 640 || canvasSize[1] != 450 || Volatile.Read(ref packageRequested) == 0)
        {
            throw new InvalidOperationException(
                $"Browser startup/input/resize/package check failed ({string.Join("x", canvasSize)}, package requested: {packageRequested}).");
        }
    }

    private static async Task FulfillBrowserRequestAsync(
        CdpSession session,
        string root,
        JsonElement parameters,
        ConcurrentQueue<string> errors,
        Action packageRequested,
        bool crossOriginIsolated)
    {
        CdpFetchPausedEvent request = JsonSerializer.Deserialize(
            parameters.GetRawText(),
            CdpJsonContext.Default.CdpFetchPausedEvent)
            ?? throw new InvalidDataException("DevTools emitted an empty Fetch.requestPaused event.");
        Uri uri = new(request.Request.Url);
        int status = (int)HttpStatusCode.OK;
        string contentType = "application/octet-stream";
        byte[] body;
        if (uri.AbsolutePath.EndsWith("/favicon.ico", StringComparison.Ordinal))
        {
            // Browsers request this implicitly; it is not part of the game's contract.
            status = (int)HttpStatusCode.NotFound;
            body = [];
        }
        else if (uri.Host == HostName && uri.AbsolutePath == "/")
        {
            contentType = "text/html; charset=utf-8";
            string allow = crossOriginIsolated ? " allow=\"cross-origin-isolated\"" : string.Empty;
            string smoke = crossOriginIsolated ? "?aibou-thread-smoke=1" : string.Empty;
            body = Encoding.UTF8.GetBytes($"<iframe width=\"800\" height=\"450\"{allow} src=\"{GameUrl}index.html{smoke}\"></iframe>");
        }
        else if (uri.Host == GameName && uri.AbsolutePath.StartsWith(UploadPath, StringComparison.Ordinal))
        {
            string relativePath = uri.AbsolutePath[UploadPath.Length..];
            if (!ToolPaths.TryResolveUnderRoot(root, relativePath, out string fullPath) || !File.Exists(fullPath))
            {
                status = (int)HttpStatusCode.NotFound;
                body = [];
            }
            else
            {
                if (relativePath.StartsWith("Content/bundles/", StringComparison.OrdinalIgnoreCase) &&
                    relativePath.EndsWith(".pak", StringComparison.OrdinalIgnoreCase))
                {
                    packageRequested();
                }
                contentType = ToolPaths.GetMimeType(fullPath);
                body = await File.ReadAllBytesAsync(fullPath);
            }
        }
        else
        {
            errors.Enqueue($"Unexpected browser request URL: {uri}");
            await session.SendAsync(
                "Fetch.failRequest",
                new CdpFetchFailParameters(request.RequestId, "Aborted"),
                CdpJsonContext.Default.CdpFetchFailParameters);
            return;
        }

        List<CdpHeader> headers = [new("Content-Type", contentType)];
        if (crossOriginIsolated)
        {
            headers.Add(new("Cross-Origin-Opener-Policy", "same-origin"));
            headers.Add(new("Cross-Origin-Embedder-Policy", "require-corp"));
            headers.Add(new("Cross-Origin-Resource-Policy", "same-site"));
        }
        await session.SendAsync(
            "Fetch.fulfillRequest",
            new CdpFetchFulfillParameters(
                request.RequestId,
                status,
                headers.ToArray(),
                Convert.ToBase64String(body)),
            CdpJsonContext.Default.CdpFetchFulfillParameters);
    }

    private static string GetExceptionMessage(JsonElement details)
    {
        if (details.TryGetProperty("exception", out JsonElement exception) &&
            exception.TryGetProperty("description", out JsonElement description))
        {
            return description.GetString() ?? "Uncaught browser exception.";
        }

        if (details.TryGetProperty("text", out JsonElement text))
        {
            return text.GetString() ?? "Uncaught browser exception.";
        }

        return "Uncaught browser exception.";
    }

    private static string GetConsoleMessage(JsonElement parameters)
    {
        if (!parameters.TryGetProperty("args", out JsonElement arguments) || arguments.ValueKind != JsonValueKind.Array)
        {
            return "Browser console error.";
        }

        List<string> parts = [];
        foreach (JsonElement argument in arguments.EnumerateArray())
        {
            if (argument.TryGetProperty("description", out JsonElement description))
            {
                parts.Add(description.GetString() ?? string.Empty);
            }
            else if (argument.TryGetProperty("value", out JsonElement value))
            {
                parts.Add(value.ToString());
            }
        }

        return string.Join(" ", parts);
    }

    private static async Task<CdpFrameTreeResponse> GetFrameTreeAsync(CdpSession session)
    {
        JsonElement result = await session.SendAsync(
            "Page.getFrameTree",
            new CdpEmptyParameters(),
            CdpJsonContext.Default.CdpEmptyParameters);
        return JsonSerializer.Deserialize(result.GetRawText(), CdpJsonContext.Default.CdpFrameTreeResponse)
            ?? throw new InvalidDataException("DevTools returned an invalid frame tree.");
    }

    internal static async Task<CdpFrameTreeResponse> WaitForFrameAsync(CdpSession session, Predicate<CdpFrame> predicate)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(FrameTimeoutSeconds);
        while (DateTimeOffset.UtcNow < deadline)
        {
            CdpFrameTreeResponse tree = await GetFrameTreeAsync(session);
            if (FindFrame(tree.FrameTree, predicate) is not null)
            {
                return tree;
            }

            await Task.Delay(CdpBrowser.PollMilliseconds);
        }

        throw new TimeoutException("Browser smoke timed out waiting for the game iframe to load.");
    }

    private static CdpFrame? FindFrame(CdpFrameTree tree, Predicate<CdpFrame> predicate)
    {
        if (predicate(tree.Frame))
        {
            return tree.Frame;
        }

        foreach (CdpFrameTree child in tree.ChildFrames ?? [])
        {
            CdpFrame? match = FindFrame(child, predicate);
            if (match is not null)
            {
                return match;
            }
        }

        return null;
    }

    internal static async Task<int> CreateContextAsync(CdpSession session, string frameId, string name)
    {
        JsonElement result = await session.SendAsync(
            "Page.createIsolatedWorld",
            new CdpCreateWorldParameters(frameId, name, true),
            CdpJsonContext.Default.CdpCreateWorldParameters);
        CdpCreateWorldResponse context = JsonSerializer.Deserialize(
            result.GetRawText(),
            CdpJsonContext.Default.CdpCreateWorldResponse)
            ?? throw new InvalidDataException("DevTools did not create an execution context.");
        return context.ExecutionContextId;
    }

    internal static async Task<JsonElement> EvaluateAsync(CdpSession session, int contextId, string expression)
    {
        JsonElement result = await session.SendAsync(
            "Runtime.evaluate",
            new CdpEvaluateParameters(expression, contextId, true, true),
            CdpJsonContext.Default.CdpEvaluateParameters);
        if (result.TryGetProperty("exceptionDetails", out JsonElement details))
        {
            throw new InvalidOperationException($"Browser evaluation of '{expression}' failed: {GetExceptionMessage(details)}");
        }
        if (!result.TryGetProperty("result", out JsonElement remote) ||
            !remote.TryGetProperty("value", out JsonElement value))
        {
            throw new InvalidOperationException("JavaScript evaluation did not return a value.");
        }

        return value;
    }

    private static double[] GetNumberArray(JsonElement value)
    {
        using JsonDocument document = JsonDocument.Parse(value.GetString() ?? "[]");
        return document.RootElement.EnumerateArray().Select(static item => item.GetDouble()).ToArray();
    }

    private static int[] GetIntegerArray(JsonElement value)
    {
        using JsonDocument document = JsonDocument.Parse(value.GetString() ?? "[]");
        return document.RootElement.EnumerateArray().Select(static item => item.GetInt32()).ToArray();
    }
}
