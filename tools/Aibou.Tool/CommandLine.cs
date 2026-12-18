using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Collections.Concurrent;

namespace Aibou.Tool;

internal static class CommandLine
{
    private static readonly string[] SupportedRids = ["win-x64", "win-arm64", "browser-wasm"];
    private static readonly IReadOnlyDictionary<string, string> MimeTypes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        [".html"] = "text/html; charset=utf-8",
        [".js"] = "text/javascript; charset=utf-8",
        [".css"] = "text/css; charset=utf-8",
        [".json"] = "application/json",
        [".wasm"] = "application/wasm",
        [".pak"] = "application/octet-stream",
        [".bin"] = "application/octet-stream",
        [".png"] = "image/png",
        [".svg"] = "image/svg+xml",
        [".woff2"] = "font/woff2"
    };

    public static async Task<int> RunAsync(string[] args)
    {
        try
        {
            if (args.Length == 0 || args[0] is "--help" or "-h" or "help")
            {
                PrintHelp();
                return 0;
            }

            return args[0] switch
            {
                "doctor" => await DoctorAsync(),
                "serve" => await ServeAsync(args[1..]),
                "publish" => await PublishAsync(args[1..]),
                "deploy" => await DeployAsync(args[1..]),
                "browser" => await BrowserCommandAsync(args[1..]),
                _ => UsageError($"Unknown command '{args[0]}'.")
            };
        }
        catch (OperationCanceledException)
        {
            return 130;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"aibou: {exception.Message}");
            return 1;
        }
    }

    private static async Task<int> DoctorAsync()
    {
        bool ok = true;
        string sdkOutput = await CaptureAsync("dotnet", ["--list-sdks"], throwOnFailure: false);
        bool hasSdk = sdkOutput.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)
            .Any(static line => line.TrimStart().StartsWith("11.", StringComparison.Ordinal));
        Report(hasSdk, ".NET SDK 11", hasSdk ? "found" : "Install .NET SDK 11.0.101 or a later 11.0 feature band.");
        ok &= hasSdk;

        string workloads = await CaptureAsync("dotnet", ["workload", "list"], throwOnFailure: false);
        bool hasWasm = workloads.Contains("wasm-tools", StringComparison.OrdinalIgnoreCase);
        Report(hasWasm, "browser-wasm workload", hasWasm ? "installed" : "Run: dotnet workload install wasm-tools");
        ok &= hasWasm;

        bool browser = await ProbeBrowserAsync();
        Report(browser, "WebGPU browser", browser
            ? "available"
            : "Install current Microsoft Edge or Chrome; set AIBOU_BROWSER=msedge or chrome.");
        ok &= browser;

        bool butler = FindExecutable("butler") is not null;
        Report(butler, "itch.io butler", butler ? "found" : "Optional: install butler and run 'butler login' before deploying.");

        bool steamcmd = FindExecutable("steamcmd") is not null;
        Report(steamcmd, "SteamCMD", steamcmd ? "found" : "Optional: install SteamCMD and authenticate before deploying.");

        Console.WriteLine(ok ? "Ready for Aibou development." : "Resolve the required items above.");
        return ok ? 0 : 1;
    }

    private static async Task<bool> ProbeBrowserAsync()
    {
        int port = GetFreePort();
        using HttpListener listener = new();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();
        Task response = RespondToProbeAsync(listener);
        try
        {
            string profileRoot = Path.Combine(Environment.CurrentDirectory, "artifacts");
            await using CdpBrowser browser = await CdpBrowser.LaunchAsync(profileRoot);
            CdpSession session = browser.Session;
            await session.SendAsync("Page.enable", new CdpEmptyParameters(), CdpJsonContext.Default.CdpEmptyParameters);
            await session.SendAsync("Runtime.enable", new CdpEmptyParameters(), CdpJsonContext.Default.CdpEmptyParameters);
            await session.SendAsync(
                "Page.navigate",
                new CdpNavigateParameters($"http://127.0.0.1:{port}/"),
                CdpJsonContext.Default.CdpNavigateParameters);
            await response;
            CdpFrameTreeResponse tree = await GetFrameTreeAsync(session);
            int contextId = await CreateContextAsync(session, tree.FrameTree.Frame.Id, "AibouDoctor");
            JsonElement gpu = await EvaluateAsync(session, contextId, "Boolean(navigator.gpu)");
            return gpu.ValueKind == JsonValueKind.True;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"WebGPU browser probe failed: {exception.Message}");
            return false;
        }
        finally
        {
            listener.Close();
            try
            {
                await response;
            }
            catch (HttpListenerException)
            {
                // Closing the listener cancels its pending context wait when the browser could not launch.
            }
        }
    }

    private static async Task RespondToProbeAsync(HttpListener listener)
    {
        HttpListenerContext context = await listener.GetContextAsync();
        context.Response.ContentType = "text/html; charset=utf-8";
        byte[] response = Encoding.UTF8.GetBytes("<!doctype html><title>Aibou WebGPU probe</title>");
        await context.Response.OutputStream.WriteAsync(response);
        context.Response.Close();
    }

    private static async Task<int> ServeAsync(string[] args)
    {
        string directory = Path.GetFullPath(args.FirstOrDefault(static argument => !argument.StartsWith("--", StringComparison.Ordinal)) ?? ".");
        int port = GetIntOption(args, "--port", 8080);
        if (port is < 1 or > 65535)
        {
            return UsageError("The port must be between 1 and 65535.");
        }
        if (!Directory.Exists(directory))
        {
            throw new DirectoryNotFoundException($"Web output directory '{directory}' does not exist.");
        }

        using CancellationTokenSource cancellation = new();
        ConsoleCancelEventHandler handler = (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cancellation.Cancel();
        };
        Console.CancelKeyPress += handler;
        try
        {
            using HttpListener listener = new();
            listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            listener.Start();
            Console.WriteLine($"Serving {directory} at http://127.0.0.1:{port}/ (Ctrl+C to stop)");
            List<Task> inFlight = [];
            while (!cancellation.IsCancellationRequested)
            {
                if (inFlight.Count >= 32)
                {
                    Task completed = await Task.WhenAny(inFlight);
                    inFlight.Remove(completed);
                    await completed;
                }
                HttpListenerContext context;
                try
                {
                    context = await listener.GetContextAsync().WaitAsync(cancellation.Token);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                inFlight.Add(RespondAsync(context, directory));
            }
            await Task.WhenAll(inFlight);
        }
        finally
        {
            Console.CancelKeyPress -= handler;
        }

        return 0;
    }

    private static async Task RespondAsync(HttpListenerContext context, string root)
    {
        try
        {
            string relative = Uri.UnescapeDataString(context.Request.Url?.AbsolutePath.TrimStart('/') ?? "");
            if (string.IsNullOrEmpty(relative))
            {
                relative = "index.html";
            }
            string fullPath = Path.GetFullPath(Path.Combine(root, relative));
            string prefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
            if (!fullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || !File.Exists(fullPath))
            {
                context.Response.StatusCode = (int)HttpStatusCode.NotFound;
                return;
            }

            context.Response.ContentType = MimeTypes.GetValueOrDefault(Path.GetExtension(fullPath), "application/octet-stream");
            context.Response.ContentLength64 = new FileInfo(fullPath).Length;
            if (context.Request.HttpMethod != "HEAD")
            {
                await using FileStream input = File.OpenRead(fullPath);
                await input.CopyToAsync(context.Response.OutputStream);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or HttpListenerException or ObjectDisposedException or ArgumentException or NotSupportedException)
        {
            context.Response.StatusCode = (int)HttpStatusCode.InternalServerError;
        }
        finally
        {
            context.Response.Close();
        }
    }

    private static async Task<int> PublishAsync(string[] args)
    {
        string rid = GetOption(args, "--rid") ?? "win-x64";
        if (!SupportedRids.Contains(rid, StringComparer.Ordinal))
        {
            return UsageError($"Unsupported RID '{rid}'. Use win-x64, win-arm64, or browser-wasm.");
        }

        string project = Path.GetFullPath(GetOption(args, "--project") ?? FindProject());
        if (!File.Exists(project))
        {
            throw new FileNotFoundException("Game project was not found.", project);
        }
        string projectName = Path.GetFileNameWithoutExtension(project);
        string releaseRoot = Path.Combine(Path.GetDirectoryName(project)!, "artifacts", "publish", rid);
        string payload = rid == "browser-wasm" ? Path.Combine(releaseRoot, "wwwroot") : Path.Combine(releaseRoot, "build");
        if (Directory.Exists(releaseRoot))
        {
            Directory.Delete(releaseRoot, recursive: true);
        }
        Directory.CreateDirectory(releaseRoot);

        List<string> publishArguments =
        [
            "publish", project, "--configuration", "Release", "--output", releaseRoot,
            "-p:AibouPackagedProject=" + projectName
        ];
        if (rid == "browser-wasm")
        {
            publishArguments.Add("-p:CopyOutputSymbolsToPublishDirectory=false");
            publishArguments.Add("-r");
            publishArguments.Add(rid);
        }
        else
        {
            publishArguments.Add("-r");
            publishArguments.Add(rid);
            publishArguments.Add("--self-contained");
            publishArguments.Add("true");
        }
        await RunAsync("dotnet", publishArguments);

        string zip = Path.Combine(releaseRoot, $"{projectName}-{rid}.zip");
        if (rid == "browser-wasm")
        {
            EnsureWebPayload(payload);
            await BrowserSmokeAsync(payload, capture: true);
            await BrowserSmokeAsync(payload, capture: false);
        }
        else
        {
            string executable = Path.Combine(payload, projectName + ".exe");
            if (!File.Exists(executable))
            {
                string dll = Path.Combine(payload, projectName + ".dll");
                if (!File.Exists(dll))
                {
                    throw new FileNotFoundException($"Published host '{projectName}' was not found in '{payload}'.");
                }
                executable = dll;
            }

            string[] captureArgs = executable.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                ? ["--smoke", "--software", "--capture-shaders"]
                : ["--smoke", "--software", "--capture-shaders"];
            string runner = executable.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? "dotnet" : executable;
            if (runner == "dotnet")
            {
                captureArgs = [executable, .. captureArgs];
            }
            await RunAsync(runner, captureArgs, workingDirectory: payload);
            string shaderArchive = Path.Combine(payload, "shaders.bin");
            if (!File.Exists(shaderArchive))
            {
                throw new InvalidDataException("Capture smoke run did not create shaders.bin.");
            }

            await RunHostSmokeAsync(executable, payload);
            StoreSymbols(payload, Path.Combine(releaseRoot, "symbols"));
        }

        if (File.Exists(zip))
        {
            File.Delete(zip);
        }
        ZipFile.CreateFromDirectory(payload, zip, CompressionLevel.Optimal, includeBaseDirectory: false);
        Console.WriteLine($"Ready: {zip}{Environment.NewLine}Unpacked: {payload}");
        return 0;
    }

    private static async Task RunHostSmokeAsync(string executable, string workingDirectory)
    {
        if (executable.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        {
            await RunAsync("dotnet", [executable, "--smoke", "--software"], workingDirectory: workingDirectory);
        }
        else
        {
            await RunAsync(executable, ["--smoke", "--software"], workingDirectory: workingDirectory);
        }
    }

    private static void StoreSymbols(string payload, string symbolsDirectory)
    {
        string[] symbols = Directory.GetFiles(payload, "*.pdb", SearchOption.TopDirectoryOnly);
        if (symbols.Length == 0)
        {
            return;
        }
        Directory.CreateDirectory(symbolsDirectory);
        foreach (string symbol in symbols)
        {
            File.Move(symbol, Path.Combine(symbolsDirectory, Path.GetFileName(symbol)), overwrite: true);
        }
    }

    private static async Task<int> DeployAsync(string[] args)
    {
        if (args.Length == 0 || args[0] is not ("itch" or "steam"))
        {
            return UsageError("Use 'aibou deploy itch' or 'aibou deploy steam'.");
        }
        string rid = GetOption(args, "--rid") ?? "win-x64";
        string project = GetOption(args, "--project") ?? FindProject();
        int publishResult = await PublishAsync(["--project", project, "--rid", rid]);
        if (publishResult != 0)
        {
            return publishResult;
        }
        string projectPath = Path.GetFullPath(project);
        string name = Path.GetFileNameWithoutExtension(projectPath);
        string release = Path.Combine(Path.GetDirectoryName(projectPath)!, "artifacts", "publish", rid);
        string payload = rid == "browser-wasm" ? Path.Combine(release, "wwwroot") : Path.Combine(release, "build");
        string channel = rid switch
        {
            "browser-wasm" => "html5",
            "win-arm64" => "windows-arm64",
            _ => "windows-x64"
        };

        if (args[0] == "itch")
        {
            string destination = GetOption(args, "--itch") ?? throw new ArgumentException("Supply --itch owner/slug.");
            string butler = FindExecutable("butler") ?? throw new FileNotFoundException("Install itch.io butler and authenticate with 'butler login'.");
            await RunAsync(butler, ["push", payload, $"{destination}:{channel}"]);
            return 0;
        }

        if (rid == "browser-wasm")
        {
            return UsageError("Steam deployment currently supports Windows RIDs only.");
        }
        string appId = GetOption(args, "--app-id") ?? throw new ArgumentException("Supply --app-id.");
        string depotId = GetOption(args, "--depot-id") ?? throw new ArgumentException("Supply --depot-id.");
        string username = GetOption(args, "--steam-user") ?? throw new ArgumentException("Supply --steam-user; passwords are never saved.");
        string steamcmd = FindExecutable("steamcmd") ?? throw new FileNotFoundException("Install SteamCMD before deploying.");
        string vdf = Path.Combine(release, "app_build.vdf");
        string contentRoot = Path.GetFileName(payload);
        string outputRoot = Path.Combine(release, "steam-output");
        Directory.CreateDirectory(outputRoot);
        string escapedName = name.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
        string escapedRoot = contentRoot.Replace("\\", "\\\\", StringComparison.Ordinal);
        string escapedOutput = outputRoot.Replace("\\", "\\\\", StringComparison.Ordinal);
        await File.WriteAllTextAsync(vdf, $$"""
            "AppBuild"
            {
                "AppID" "{{appId}}"
                "Desc" "{{escapedName}} {{rid}}"
                "BuildOutput" "{{escapedOutput}}"
                "ContentRoot" "{{escapedRoot}}"
                "Depots"
                {
                    "{{depotId}}"
                    {
                        "FileMapping"
                        {
                            "LocalPath" "*"
                            "DepotPath" "."
                            "Recursive" "1"
                        }
                    }
                }
            }
            """);
        await RunAsync(steamcmd, ["+login", username, "+run_app_build", vdf, "+quit"]);
        Console.WriteLine("SteamPipe staged a build. Setting a live branch remains a Steamworks decision.");
        return 0;
    }

    private static async Task<int> BrowserCommandAsync(string[] args)
    {
        if (args.Length != 2 || args[0] != "smoke" || !Directory.Exists(args[1]))
        {
            return UsageError("Usage: aibou browser smoke <web-output-directory>");
        }
        await BrowserSmokeAsync(Path.GetFullPath(args[1]), capture: false);
        return 0;
    }

    private static async Task BrowserSmokeAsync(string root, bool capture)
    {
        await using CdpBrowser browser = await CdpBrowser.LaunchAsync(root);
        CdpSession session = browser.Session;
        ConcurrentQueue<string> errors = new();
        int archiveRequested = 0;
        session.SetEventHandler(async @event =>
        {
            if (@event.Method == "Fetch.requestPaused")
            {
                await FulfillBrowserRequestAsync(session, root, @event.Parameters, errors, () => Interlocked.Exchange(ref archiveRequested, 1));
            }
            else if (@event.Method == "Runtime.exceptionThrown")
            {
                JsonElement details = @event.Parameters.GetProperty("exceptionDetails");
                string text = details.TryGetProperty("exception", out JsonElement exception) &&
                              exception.TryGetProperty("description", out JsonElement description)
                    ? description.GetString() ?? "Uncaught browser exception."
                    : details.TryGetProperty("text", out JsonElement textElement) ? textElement.GetString() ?? "Uncaught browser exception." : "Uncaught browser exception.";
                errors.Enqueue(text);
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
                new CdpFetchPattern("https://host.test/*"),
                new CdpFetchPattern("https://game.test/*")
            ]),
            CdpJsonContext.Default.CdpFetchEnableParameters);
        if (capture)
        {
            await session.SendAsync(
                "Page.addScriptToEvaluateOnNewDocument",
                new CdpScriptParameters("globalThis.aibouCapture = true;"),
                CdpJsonContext.Default.CdpScriptParameters);
        }
        await session.SendAsync(
            "Page.navigate",
            new CdpNavigateParameters("https://host.test/"),
            CdpJsonContext.Default.CdpNavigateParameters);

        CdpFrameTreeResponse frameTree = await WaitForFrameAsync(session, static frame =>
            frame.Url.StartsWith("https://game.test/upload/", StringComparison.Ordinal));
        int gameContext = await CreateContextAsync(session, FindFrame(frameTree.FrameTree, static frame =>
            frame.Url.StartsWith("https://game.test/upload/", StringComparison.Ordinal))!.Id, "AibouGame");
        int hostContext = await CreateContextAsync(session, frameTree.FrameTree.Frame.Id, "AibouHost");
        string status = "Loading";
        for (int attempt = 0; attempt < 240 && status.Contains("Loading", StringComparison.OrdinalIgnoreCase); attempt++)
        {
            await Task.Delay(250);
            status = (await EvaluateAsync(session, gameContext, "document.querySelector('#status')?.textContent ?? 'missing'")).GetString() ?? "missing";
        }
        if (!string.IsNullOrWhiteSpace(status))
        {
            throw new InvalidOperationException($"Browser starter failed: {status}");
        }

        if (capture)
        {
            string shaderBytes = (await EvaluateAsync(
                session,
                gameContext,
                "Array.from(globalThis.exportShaders()).join(',')")).GetString() ?? string.Empty;
            if (shaderBytes.Length == 0)
            {
                throw new InvalidDataException("Browser shader capture returned an empty archive.");
            }
            byte[] archive = shaderBytes.Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(static value => byte.Parse(value, CultureInfo.InvariantCulture))
                .ToArray();
            await File.WriteAllBytesAsync(Path.Combine(root, "shaders.bin"), archive);
        }
        else
        {
            double[] iframe = GetNumberArray(await EvaluateAsync(session, hostContext, "JSON.stringify((() => { const r = document.querySelector('iframe').getBoundingClientRect(); return [r.x, r.y]; })())"));
            double[] canvas = GetNumberArray(await EvaluateAsync(session, gameContext, "JSON.stringify((() => { const r = document.querySelector('#game').getBoundingClientRect(); return [r.x, r.y, r.width, r.height]; })())"));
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
            _ = await EvaluateAsync(session, gameContext, "await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)))");
            int[] canvasSize = GetIntegerArray(await EvaluateAsync(
                session,
                gameContext,
                "JSON.stringify([document.querySelector('#game').width, document.querySelector('#game').height])"));
            if (canvasSize.Length != 2 || canvasSize[0] != 640 || canvasSize[1] != 450 || Volatile.Read(ref archiveRequested) == 0)
            {
                throw new InvalidOperationException($"Browser startup/input/resize/archive check failed ({string.Join("x", canvasSize)}, archive requested: {archiveRequested}).");
            }
        }
        if (errors.Count != 0)
        {
            throw new InvalidOperationException("Browser smoke failed: " + string.Join(Environment.NewLine, errors));
        }
        Console.WriteLine(capture ? "Browser shader capture smoke passed." : "Browser strict smoke passed.");
    }

    private static async Task FulfillBrowserRequestAsync(
        CdpSession session,
        string root,
        JsonElement parameters,
        ConcurrentQueue<string> errors,
        Action archiveRequested)
    {
        CdpFetchPausedEvent request = JsonSerializer.Deserialize(parameters.GetRawText(), CdpJsonContext.Default.CdpFetchPausedEvent)
            ?? throw new InvalidDataException("DevTools emitted an empty Fetch.requestPaused event.");
        Uri uri = new(request.Request.Url);
        int status = (int)HttpStatusCode.OK;
        string contentType = "application/octet-stream";
        byte[] body;
        if (uri.Host == "host.test" && uri.AbsolutePath == "/")
        {
            contentType = "text/html; charset=utf-8";
            body = Encoding.UTF8.GetBytes("<iframe width=\"800\" height=\"450\" src=\"https://game.test/upload/index.html\"></iframe>");
        }
        else if (uri.Host == "game.test" && uri.AbsolutePath.StartsWith("/upload/", StringComparison.Ordinal))
        {
            string relative = Uri.UnescapeDataString(uri.AbsolutePath["/upload/".Length..]);
            string fullPath = Path.GetFullPath(Path.Combine(root, relative));
            string rootPrefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
            if (string.Equals(fullPath, Path.Combine(root, "shaders.bin"), StringComparison.OrdinalIgnoreCase))
            {
                archiveRequested();
            }
            if (!fullPath.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase) || !File.Exists(fullPath))
            {
                status = (int)HttpStatusCode.NotFound;
                body = [];
            }
            else
            {
                contentType = MimeTypes.GetValueOrDefault(Path.GetExtension(fullPath), "application/octet-stream");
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

        await session.SendAsync(
            "Fetch.fulfillRequest",
            new CdpFetchFulfillParameters(
                request.RequestId,
                status,
                [new CdpHeader("Content-Type", contentType)],
                Convert.ToBase64String(body)),
            CdpJsonContext.Default.CdpFetchFulfillParameters);
    }

    private static string GetConsoleMessage(JsonElement parameters)
    {
        if (!parameters.TryGetProperty("args", out JsonElement arguments) || arguments.ValueKind != JsonValueKind.Array)
        {
            return "Browser console error.";
        }
        return string.Join(" ", arguments.EnumerateArray().Select(static argument =>
            argument.TryGetProperty("description", out JsonElement description)
                ? description.GetString()
                : argument.TryGetProperty("value", out JsonElement value) ? value.ToString() : null));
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

    private static async Task<CdpFrameTreeResponse> WaitForFrameAsync(CdpSession session, Predicate<CdpFrame> predicate)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(60);
        while (DateTimeOffset.UtcNow < deadline)
        {
            CdpFrameTreeResponse tree = await GetFrameTreeAsync(session);
            if (FindFrame(tree.FrameTree, predicate) is not null)
            {
                return tree;
            }
            await Task.Delay(100);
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

    private static async Task<int> CreateContextAsync(CdpSession session, string frameId, string name)
    {
        JsonElement result = await session.SendAsync(
            "Page.createIsolatedWorld",
            new CdpCreateWorldParameters(frameId, name, true),
            CdpJsonContext.Default.CdpCreateWorldParameters);
        CdpCreateWorldResponse context = JsonSerializer.Deserialize(result.GetRawText(), CdpJsonContext.Default.CdpCreateWorldResponse)
            ?? throw new InvalidDataException("DevTools did not create an execution context.");
        return context.ExecutionContextId;
    }

    private static async Task<JsonElement> EvaluateAsync(CdpSession session, int contextId, string expression)
    {
        JsonElement result = await session.SendAsync(
            "Runtime.evaluate",
            new CdpEvaluateParameters(expression, contextId, true, true),
            CdpJsonContext.Default.CdpEvaluateParameters);
        if (result.TryGetProperty("exceptionDetails", out JsonElement details))
        {
            string error = details.TryGetProperty("text", out JsonElement text) ? text.GetString() ?? "JavaScript evaluation failed." : "JavaScript evaluation failed.";
            throw new InvalidOperationException(error);
        }
        if (!result.TryGetProperty("result", out JsonElement remote) || !remote.TryGetProperty("value", out JsonElement value))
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

    private static void EnsureWebPayload(string payload)
    {
        string[] required = ["index.html", "main.js", "_framework/dotnet.js", "aibou-webgpu.js", "aibou-audio.js"];
        foreach (string file in required)
        {
            if (!File.Exists(Path.Combine(payload, file.Replace('/', Path.DirectorySeparatorChar))))
            {
                throw new FileNotFoundException($"Browser publish is missing '{file}' under '{payload}'.");
            }
        }
    }

    private static int GetFreePort()
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static string FindProject()
    {
        string[] projects = Directory.GetFiles(Environment.CurrentDirectory, "*.csproj", SearchOption.TopDirectoryOnly);
        return projects.Length switch
        {
            1 => projects[0],
            0 => throw new FileNotFoundException("No .csproj in the current directory. Supply --project <game.csproj>."),
            _ => throw new InvalidOperationException("More than one .csproj found. Supply --project <game.csproj>.")
        };
    }

    private static void Report(bool success, string name, string detail)
    {
        Console.WriteLine($"{(success ? "[ok]" : "[missing]")} {name}: {detail}");
    }

    private static void PrintHelp()
    {
        Console.WriteLine("""
            Aibou game tool
              aibou doctor
              aibou serve <web-output-directory> [--port 8080]
              aibou publish [--project game.csproj] [--rid win-x64|win-arm64|browser-wasm]
              aibou deploy itch [--project game.csproj] [--rid RID] --itch owner/slug
              aibou deploy steam [--project game.csproj] [--rid win-x64|win-arm64] --app-id ID --depot-id ID --steam-user USER
              aibou browser smoke <web-output-directory>
            """);
    }

    private static string? GetOption(string[] args, string name)
    {
        int index = Array.IndexOf(args, name);
        if (index < 0)
        {
            return null;
        }
        if (index + 1 >= args.Length || args[index + 1].StartsWith("--", StringComparison.Ordinal))
        {
            throw new ArgumentException($"Option '{name}' requires a value.");
        }
        return args[index + 1];
    }

    private static int GetIntOption(string[] args, string name, int defaultValue)
    {
        string? value = GetOption(args, name);
        return value is null
            ? defaultValue
            : int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int parsed)
                ? parsed
                : throw new ArgumentException($"Option '{name}' must be an integer.");
    }

    private static string? FindExecutable(string name)
    {
        string? path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }
        string[] suffixes = OperatingSystem.IsWindows() ? [".exe", ".cmd", ".bat", ""] : ["", ".sh"];
        foreach (string directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (string suffix in suffixes)
            {
                string candidate = Path.Combine(directory, name + suffix);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }
        return null;
    }

    private static async Task RunAsync(string executable, IEnumerable<string> arguments, string? workingDirectory = null)
    {
        ProcessStartInfo startInfo = new(executable)
        {
            UseShellExecute = false,
            WorkingDirectory = workingDirectory ?? Environment.CurrentDirectory
        };
        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }
        using Process process = Process.Start(startInfo)
            ?? throw new InvalidOperationException($"Failed to start '{executable}'.");
        await process.WaitForExitAsync();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"'{executable}' failed with exit code {process.ExitCode}.");
        }
    }

    private static async Task<string> CaptureAsync(string executable, IEnumerable<string> arguments, bool throwOnFailure)
    {
        ProcessStartInfo startInfo = new(executable)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }
        using Process process = Process.Start(startInfo)
            ?? throw new InvalidOperationException($"Failed to start '{executable}'.");
        string output = await process.StandardOutput.ReadToEndAsync();
        string error = await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        if (throwOnFailure && process.ExitCode != 0)
        {
            throw new InvalidOperationException($"{executable} exited with {process.ExitCode}: {error}");
        }
        return output;
    }

    private static int UsageError(string message)
    {
        Console.Error.WriteLine(message);
        PrintHelp();
        return 2;
    }
}
