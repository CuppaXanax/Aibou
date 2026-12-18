using System.Buffers;
using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Threading.Channels;
using System.Diagnostics;

namespace Aibou.Tool;

internal sealed class CdpBrowser : IAsyncDisposable
{
    private readonly Process _process;
    private readonly string _profileDirectory;
    private readonly CdpSession _session;
    private bool _disposed;

    private CdpBrowser(Process process, string profileDirectory, CdpSession session)
    {
        _process = process;
        _profileDirectory = profileDirectory;
        _session = session;
    }

    public CdpSession Session => _session;

    public static async Task<CdpBrowser> LaunchAsync()
    {
        string executable = ResolveBrowserExecutable();
        string profile = Path.Combine(Path.GetTempPath(), $"aibou-browser-{Guid.NewGuid():N}");
        Directory.CreateDirectory(profile);

        ProcessStartInfo startInfo = new(executable)
        {
            UseShellExecute = false,
            // Chromium logs routine component errors to stderr; keep them out of tool output.
            RedirectStandardError = true,
            WorkingDirectory = profile
        };
        startInfo.ArgumentList.Add("--headless=new");
        startInfo.ArgumentList.Add("--remote-debugging-port=0");
        startInfo.ArgumentList.Add($"--user-data-dir={profile}");
        startInfo.ArgumentList.Add("--no-first-run");
        startInfo.ArgumentList.Add("--no-default-browser-check");
        startInfo.ArgumentList.Add("--disable-background-networking");
        startInfo.ArgumentList.Add("--disable-extensions");
        startInfo.ArgumentList.Add("--enable-unsafe-webgpu");
        startInfo.ArgumentList.Add("--enable-unsafe-swiftshader");
        // Keep the cross-origin game iframe in the page's process so page-level Fetch interception
        // serves its subresources. Origin checks still apply; only process isolation is relaxed.
        startInfo.ArgumentList.Add("--disable-site-isolation-trials");
        startInfo.ArgumentList.Add("--disable-features=IsolateOrigins,site-per-process");
        if (!OperatingSystem.IsWindows())
        {
            startInfo.ArgumentList.Add("--no-sandbox");
        }

        Process process = Process.Start(startInfo)
            ?? throw new InvalidOperationException($"Could not start browser executable '{executable}'.");

        process.ErrorDataReceived += static (_, _) => { };

        process.BeginErrorReadLine();
        try
        {
            string activePortFile = Path.Combine(profile, "DevToolsActivePort");
            string? webSocketUrl = null;
            DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(15);
            while (DateTimeOffset.UtcNow < deadline)
            {
                if (process.HasExited)
                {
                    throw new InvalidOperationException($"Browser exited with code {process.ExitCode} before enabling DevTools.");
                }
                if (File.Exists(activePortFile))
                {
                    try
                    {
                        string[] lines = await File.ReadAllLinesAsync(activePortFile);
                        if (lines.Length >= 2 && int.TryParse(lines[0], out int port))
                        {
                            using HttpClient client = new();
                            string targetsJson = await client.GetStringAsync($"http://127.0.0.1:{port}/json/list");
                            DevToolsTarget[]? targets = JsonSerializer.Deserialize(targetsJson, CdpJsonContext.Default.DevToolsTargetArray);
                            webSocketUrl = targets?.FirstOrDefault(static target => target.Type == "page")?.WebSocketDebuggerUrl;
                            if (!string.IsNullOrWhiteSpace(webSocketUrl))
                            {
                                break;
                            }
                        }
                    }
                    catch (IOException)
                    {
                        // Chrome writes DevToolsActivePort atomically; retry if the file is mid-write.
                    }
                }
                await Task.Delay(100);
            }

            if (string.IsNullOrWhiteSpace(webSocketUrl))
            {
                throw new TimeoutException("Browser did not expose a page on the Chrome DevTools Protocol within 15 seconds.");
            }

            ClientWebSocket socket = new();
            await socket.ConnectAsync(new Uri(webSocketUrl), CancellationToken.None);
            return new CdpBrowser(process, profile, new CdpSession(socket));
        }
        catch
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync();
            }
            process.Dispose();
            await DeleteProfileAsync(profile);
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        await _session.DisposeAsync();
        if (!_process.HasExited)
        {
            _process.Kill(entireProcessTree: true);
            await _process.WaitForExitAsync();
        }
        _process.Dispose();
        await DeleteProfileAsync(_profileDirectory);
    }
    // Browser helper processes can hold profile files briefly after the main process exits.
    // Cleanup is best effort so it never masks the smoke result.
    private static async Task DeleteProfileAsync(string profile)
    {
        for (int attempt = 0; attempt < 20; attempt++)
        {
            try
            {
                Directory.Delete(profile, recursive: true);
                return;
            }
            catch (DirectoryNotFoundException)
            {
                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                await Task.Delay(250);
            }
        }

        Console.Error.WriteLine($"aibou: could not remove temporary browser profile '{profile}'.");
    }


    private static string ResolveBrowserExecutable()
    {
        string? configured = Environment.GetEnvironmentVariable("AIBOU_BROWSER");
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured))
        {
            return Path.GetFullPath(configured);
        }

        string channel = configured?.Trim().ToLowerInvariant() ?? "msedge";
        string[] candidates = channel switch
        {
            "chrome" or "google-chrome" =>
            [
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Google", "Chrome", "Application", "chrome.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Google", "Chrome", "Application", "chrome.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Google", "Chrome", "Application", "chrome.exe")
            ],
            "msedge" or "edge" =>
            [
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Microsoft", "Edge", "Application", "msedge.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Microsoft", "Edge", "Application", "msedge.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Edge", "Application", "msedge.exe")
            ],
            _ => []
        };

        string? installed = candidates.FirstOrDefault(File.Exists);
        if (installed is not null)
        {
            return installed;
        }
        string[] executableNames = channel switch
        {
            "chrome" or "google-chrome" => ["chrome", "chrome.exe", "google-chrome"],
            "msedge" or "edge" => ["msedge", "msedge.exe"],
            _ => []
        };
        installed = FindOnPath(executableNames);
        if (installed is not null)
        {
            return installed;
        }
        throw new FileNotFoundException(
            $"Could not find browser '{channel}'. Install current Edge or Chrome, or set AIBOU_BROWSER to its executable path.");
    }

    private static string? FindOnPath(IEnumerable<string> names)
    {
        string? path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }
        foreach (string directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (string name in names)
            {
                string candidate = Path.Combine(directory, name);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }
        return null;
    }
}

internal sealed class CdpSession : IAsyncDisposable
{
    private readonly ClientWebSocket _socket;
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonElement>> _pending = new();
    private readonly Channel<CdpEvent> _events = Channel.CreateBounded<CdpEvent>(
        new BoundedChannelOptions(256) { FullMode = BoundedChannelFullMode.Wait, SingleReader = true, SingleWriter = true });
    private readonly Task _receiveTask;
    private readonly Task _eventTask;
    private Func<CdpEvent, Task>? _eventHandler;
    private int _nextId;

    public CdpSession(ClientWebSocket socket)
    {
        _socket = socket;
        _receiveTask = Task.Run(ReceiveAsync);
        _eventTask = Task.Run(ProcessEventsAsync);
    }

    public void SetEventHandler(Func<CdpEvent, Task> handler)
    {
        _eventHandler = handler;
    }

    public async Task<JsonElement> SendAsync<TParameters>(
        string method,
        TParameters parameters,
        JsonTypeInfo<TParameters> parametersType,
        CancellationToken cancellationToken = default)
    {
        using CancellationTokenSource linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token, cancellationToken);
        CancellationToken commandToken = linkedCancellation.Token;
        int id = Interlocked.Increment(ref _nextId);
        TaskCompletionSource<JsonElement> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_pending.TryAdd(id, completion))
        {
            throw new InvalidOperationException("Could not register a DevTools command.");
        }

        try
        {
            JsonElement parameterElement = JsonSerializer.SerializeToElement(parameters, parametersType);
            byte[] message = JsonSerializer.SerializeToUtf8Bytes(
                new CdpCommand(id, method, parameterElement),
                CdpJsonContext.Default.CdpCommand);
            await _sendLock.WaitAsync(commandToken);
            try
            {
                await _socket.SendAsync(message, WebSocketMessageType.Text, endOfMessage: true, commandToken);
            }
            finally
            {
                _sendLock.Release();
            }
            return await completion.Task.WaitAsync(commandToken);
        }
        finally
        {
            _pending.TryRemove(id, out _);
        }
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        _events.Writer.TryComplete();
        _socket.Abort();
        await _receiveTask;
        await _eventTask;
        _socket.Dispose();
        _sendLock.Dispose();
        _stop.Dispose();
    }

    private async Task ReceiveAsync()
    {
        byte[] buffer = ArrayPool<byte>.Shared.Rent(16 * 1024);
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                using MemoryStream message = new();
                ValueWebSocketReceiveResult result;
                do
                {
                    result = await _socket.ReceiveAsync(buffer.AsMemory(), _stop.Token);
                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        return;
                    }
                    message.Write(buffer, 0, result.Count);
                }
                while (!result.EndOfMessage);

                using JsonDocument document = JsonDocument.Parse(message.ToArray());
                JsonElement root = document.RootElement;
                if (root.TryGetProperty("id", out JsonElement idElement))
                {
                    int id = idElement.GetInt32();
                    if (_pending.TryGetValue(id, out TaskCompletionSource<JsonElement>? completion))
                    {
                        if (root.TryGetProperty("error", out JsonElement error))
                        {
                            string messageText = error.TryGetProperty("message", out JsonElement text)
                                ? text.GetString() ?? "Unknown protocol error."
                                : "Unknown protocol error.";
                            completion.TrySetException(new InvalidOperationException($"DevTools command failed: {messageText}"));
                        }
                        else if (root.TryGetProperty("result", out JsonElement response))
                        {
                            completion.TrySetResult(response.Clone());
                        }
                        else
                        {
                            using JsonDocument empty = JsonDocument.Parse("{}");
                            completion.TrySetResult(empty.RootElement.Clone());
                        }
                    }
                }
                else if (root.TryGetProperty("method", out JsonElement methodElement) &&
                         root.TryGetProperty("params", out JsonElement parameters))
                {
                    await _events.Writer.WriteAsync(new CdpEvent(methodElement.GetString()!, parameters.Clone()), _stop.Token);
                }
            }
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested)
        {
        }
        catch (WebSocketException) when (_stop.IsCancellationRequested)
        {
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
            _events.Writer.TryComplete();
            foreach (TaskCompletionSource<JsonElement> completion in _pending.Values)
            {
                completion.TrySetException(new IOException("The browser DevTools connection closed."));
            }
        }
    }

    private async Task ProcessEventsAsync()
    {
        try
        {
            await foreach (CdpEvent @event in _events.Reader.ReadAllAsync(_stop.Token))
            {
                Func<CdpEvent, Task>? handler = _eventHandler;
                if (handler is null)
                {
                    continue;
                }
                
                try
                {
                    await handler(@event);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    // A failed handler must not stop dispatch; later Fetch.requestPaused events would hang.
                    Console.Error.WriteLine($"aibou: DevTools event '{@event.Method}' failed: {exception.Message}");
                }
            }
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested)
        {
        }
    }
}

internal sealed record CdpEvent(string Method, JsonElement Parameters);
internal sealed record CdpCommand(int Id, string Method, JsonElement Params);
internal sealed record DevToolsTarget(string Type, string WebSocketDebuggerUrl);
internal sealed record CdpEmptyParameters();
internal sealed record CdpNavigateParameters(string Url);
internal sealed record CdpScriptParameters(string Source);
internal sealed record CdpFetchPattern(string UrlPattern);
internal sealed record CdpFetchEnableParameters(CdpFetchPattern[] Patterns);
internal sealed record CdpHeader(string Name, string Value);
internal sealed record CdpFetchFulfillParameters(string RequestId, int ResponseCode, CdpHeader[] ResponseHeaders, string Body);
internal sealed record CdpFetchFailParameters(string RequestId, string ErrorReason);
internal sealed record CdpRequest(string Url);
internal sealed record CdpFetchPausedEvent(string RequestId, CdpRequest Request);
internal sealed record CdpFrame(string Id, string Url);
internal sealed record CdpFrameTree(CdpFrame Frame, CdpFrameTree[]? ChildFrames);
internal sealed record CdpFrameTreeResponse(CdpFrameTree FrameTree);
internal sealed record CdpCreateWorldParameters(string FrameId, string WorldName, [property: JsonPropertyName("grantUniveralAccess")] bool GrantUniversalAccess);
internal sealed record CdpCreateWorldResponse(int ExecutionContextId);
internal sealed record CdpEvaluateParameters(string Expression, int ContextId, bool ReturnByValue, bool AwaitPromise);
internal sealed record CdpMouseParameters(string Type, double X, double Y, string Button, int ClickCount);
internal sealed record CdpKeyParameters(string Type, string Key, string Code, int WindowsVirtualKeyCode);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(DevToolsTarget[]))]
[JsonSerializable(typeof(CdpCommand))]
[JsonSerializable(typeof(CdpEmptyParameters))]
[JsonSerializable(typeof(CdpNavigateParameters))]
[JsonSerializable(typeof(CdpScriptParameters))]
[JsonSerializable(typeof(CdpFetchEnableParameters))]
[JsonSerializable(typeof(CdpFetchFulfillParameters))]
[JsonSerializable(typeof(CdpFetchFailParameters))]
[JsonSerializable(typeof(CdpFetchPausedEvent))]
[JsonSerializable(typeof(CdpFrameTreeResponse))]
[JsonSerializable(typeof(CdpCreateWorldParameters))]
[JsonSerializable(typeof(CdpCreateWorldResponse))]
[JsonSerializable(typeof(CdpEvaluateParameters))]
[JsonSerializable(typeof(CdpMouseParameters))]
[JsonSerializable(typeof(CdpKeyParameters))]
internal partial class CdpJsonContext : JsonSerializerContext;
