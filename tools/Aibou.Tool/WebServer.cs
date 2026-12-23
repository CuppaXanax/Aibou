using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text;

namespace Aibou.Tool;

internal sealed class WebServer : IAsyncDisposable
{
    private const string ReloadScript = """
        const badge=document.createElement('div');
        badge.style.cssText='position:fixed;top:8px;right:8px;z-index:2147483647;padding:6px 10px;background:#222;color:#fff;font:13px sans-serif;border-radius:4px;display:none';
        badge.textContent='Rebuilding…';
        document.documentElement.appendChild(badge);
        const events=new EventSource('/_aibou/events');
        events.addEventListener('building',()=>{badge.style.display='block'});
        events.addEventListener('build-error',event=>{
            if(typeof event.data!=='string'){return}
            badge.style.display='none';
            let overlay=document.getElementById('aibou-watch-error');
            if(!overlay){
                overlay=document.createElement('pre');
                overlay.id='aibou-watch-error';
                overlay.style.cssText='position:fixed;top:0;left:0;right:0;z-index:2147483647;margin:0;padding:16px;background:#8b0000;color:#fff;white-space:pre-wrap;font:13px monospace';
                document.documentElement.appendChild(overlay)
            }
            overlay.textContent=event.data
        });
        events.addEventListener('reload',()=>{location.reload()});
        """;
    private readonly bool _development;
    private bool _crossOriginIsolated;
    private readonly ConcurrentDictionary<int, SseClient> _clients = new();
    private readonly CancellationTokenSource _disposeCancellation = new();
    private readonly object _resolverLock = new();
    private IWebFileResolver _resolver;
    private HttpListener? _listener;
    private int _nextClientId;

    public WebServer(IWebFileResolver resolver, int port, bool development, bool crossOriginIsolated = false)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        _resolver = resolver;
        if (port is < 1 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(port), "The port must be between 1 and 65535.");
        }

        Port = port;
        _development = development;
        _crossOriginIsolated = crossOriginIsolated;
    }

    private int Port { get; }

    public void SetRoot(IWebFileResolver resolver, bool crossOriginIsolated)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        lock (_resolverLock)
        {
            _resolver = resolver;
            _crossOriginIsolated = crossOriginIsolated;
        }
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        HttpListener listener = new();
        if (Interlocked.CompareExchange(ref _listener, listener, null) is not null)
        {
            listener.Close();
            throw new InvalidOperationException("The web server is already running.");
        }

        using CancellationTokenSource linkedCancellation =
            CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _disposeCancellation.Token);
        listener.Prefixes.Add($"http://127.0.0.1:{Port}/");
        listener.Start();
        List<Task> inFlight = [];
        List<Task> eventStreams = [];
        try
        {
            while (!linkedCancellation.IsCancellationRequested)
            {
                HttpListenerContext context;
                try
                {
                    context = await listener.GetContextAsync().WaitAsync(linkedCancellation.Token);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (HttpListenerException) when (linkedCancellation.IsCancellationRequested)
                {
                    break;
                }

                if (_development && IsEventsRequest(context.Request))
                {
                    for (int index = eventStreams.Count - 1; index >= 0; index--)
                    {
                        if (!eventStreams[index].IsCompleted)
                        {
                            continue;
                        }

                        Task completed = eventStreams[index];
                        eventStreams.RemoveAt(index);
                        await completed;
                    }

                    eventStreams.Add(ServeEventsAsync(context, linkedCancellation.Token));
                    continue;
                }

                if (inFlight.Count >= 32)
                {
                    Task completed = await Task.WhenAny(inFlight);
                    inFlight.Remove(completed);
                    await completed;
                }

                inFlight.Add(RespondAsync(context));
            }
        }
        finally
        {
            listener.Close();
            _listener = null;
            _disposeCancellation.Cancel();
            await Task.WhenAll(inFlight);
            await Task.WhenAll(eventStreams);
        }
    }

    public async ValueTask NotifyAsync(string eventName, string data)
    {
        if (!_development)
        {
            return;
        }

        string formatted = FormatEvent(eventName, data);
        foreach ((int id, SseClient client) in _clients)
        {
            if (!await client.WriteAsync(formatted) && _clients.TryRemove(id, out _))
            {
                await client.DisposeAsync();
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        _disposeCancellation.Cancel();
        _listener?.Close();
        foreach ((int id, SseClient client) in _clients)
        {
            if (_clients.TryRemove(id, out _))
            {
                await client.DisposeAsync();
            }
        }

        _disposeCancellation.Dispose();
    }

    internal static string InjectReloadScript(string html)
    {
        const string script = "<script src=\"/_aibou/reload.js\"></script>";
        if (HasReloadScript(html))
        {
            return html;
        }

        int bodyEnd = html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
        return bodyEnd < 0
            ? html + script
            : html.Insert(bodyEnd, script);
    }

    private static bool HasReloadScript(string html)
    {
        int searchStart = 0;
        while (true)
        {
            int scriptStart = html.IndexOf("<script", searchStart, StringComparison.OrdinalIgnoreCase);
            if (scriptStart < 0)
            {
                return false;
            }

            int tagStart = scriptStart + "<script".Length;
            if (tagStart < html.Length && !char.IsWhiteSpace(html[tagStart]) && html[tagStart] != '>')
            {
                searchStart = tagStart;
                continue;
            }

            int tagEnd = html.IndexOf('>', tagStart);
            if (tagEnd < 0)
            {
                return false;
            }

            if (html.AsSpan(tagStart, tagEnd - tagStart)
                .IndexOf("/_aibou/reload.js", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            searchStart = tagEnd + 1;
        }
    }

    internal static string FormatEvent(string name, string data)
    {
        StringBuilder formatted = new();
        formatted.Append("event: ").Append(name).Append('\n');
        string normalized = data.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        foreach (string line in normalized.Split('\n'))
        {
            formatted.Append("data: ").Append(line).Append('\n');
        }

        formatted.Append('\n');
        return formatted.ToString();
    }

    private async Task RespondAsync(HttpListenerContext context)
    {
        try
        {
            (IWebFileResolver resolver, bool crossOriginIsolated) = GetRoot();
            if (crossOriginIsolated)
            {
                context.Response.Headers["Cross-Origin-Opener-Policy"] = "same-origin";
                context.Response.Headers["Cross-Origin-Embedder-Policy"] = "require-corp";
            }

            if (_development)
            {
                context.Response.Headers[HttpResponseHeader.CacheControl] = "no-store";
            }

            string requestedPath = context.Request.Url?.AbsolutePath ?? "/";
            string relativePath = requestedPath.TrimStart('/');
            if (string.IsNullOrEmpty(relativePath))
            {
                relativePath = "index.html";
            }
            if (_development && relativePath.Equals("_aibou/reload.js", StringComparison.OrdinalIgnoreCase))
            {
                byte[] script = System.Text.Encoding.UTF8.GetBytes(ReloadScript);
                context.Response.ContentType = "text/javascript";
                context.Response.ContentLength64 = script.Length;
                if (!string.Equals(context.Request.HttpMethod, "HEAD", StringComparison.OrdinalIgnoreCase))
                {
                    await context.Response.OutputStream.WriteAsync(script);
                }

                return;
            }

            if (!resolver.TryResolve(relativePath, out string fullPath))
            {
                context.Response.StatusCode = (int)HttpStatusCode.NotFound;
                return;
            }

            string relativeNormalized = relativePath.Replace('\\', '/');
            string servedPath = fullPath;
            string? encoding = null;
            if (!_development)
            {
                (string? compressedPath, string? contentEncoding) =
                    FindPrecompressedFile(fullPath, context.Request.Headers["Accept-Encoding"]);
                if (compressedPath is not null)
                {
                    servedPath = compressedPath;
                    encoding = contentEncoding;
                }
            }

            context.Response.ContentType = ToolPaths.GetMimeType(fullPath);
            context.Response.Headers[HttpResponseHeader.Vary] = "Accept-Encoding";
            if (encoding is not null)
            {
                context.Response.Headers[HttpResponseHeader.ContentEncoding] = encoding;
            }

            if (!_development)
            {
                context.Response.ContentLength64 = new FileInfo(servedPath).Length;
                context.Response.Headers[HttpResponseHeader.CacheControl] = IsContentManifest(relativeNormalized)
                    ? "no-cache, must-revalidate"
                    : IsHashNamedBundle(relativeNormalized)
                        ? "public, max-age=31536000, immutable"
                        : "no-cache";
                if (!string.Equals(context.Request.HttpMethod, "HEAD", StringComparison.OrdinalIgnoreCase))
                {
                    await using FileStream input = File.OpenRead(servedPath);
                    await input.CopyToAsync(context.Response.OutputStream);
                }

                return;
            }

            if (Path.GetFileName(fullPath).Equals("index.html", StringComparison.OrdinalIgnoreCase))
            {
                byte[] content = System.Text.Encoding.UTF8.GetBytes(InjectReloadScript(await File.ReadAllTextAsync(fullPath)));
                context.Response.ContentLength64 = content.Length;
                if (!string.Equals(context.Request.HttpMethod, "HEAD", StringComparison.OrdinalIgnoreCase))
                {
                    await context.Response.OutputStream.WriteAsync(content);
                }
            }
            else
            {
                context.Response.ContentLength64 = new FileInfo(servedPath).Length;
                if (!string.Equals(context.Request.HttpMethod, "HEAD", StringComparison.OrdinalIgnoreCase))
                {
                    await using FileStream input = File.OpenRead(servedPath);
                    await input.CopyToAsync(context.Response.OutputStream);
                }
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

    private async Task ServeEventsAsync(HttpListenerContext context, CancellationToken cancellationToken)
    {
        SseClient? client = null;
        int id = Interlocked.Increment(ref _nextClientId);
        try
        {
            context.Response.ContentType = "text/event-stream";
            context.Response.Headers[HttpResponseHeader.CacheControl] = "no-store";
            context.Response.SendChunked = true;
            context.Response.KeepAlive = true;
            client = new SseClient(context.Response);
            _clients[id] = client;
            await context.Response.OutputStream.FlushAsync(cancellationToken);
            while (!cancellationToken.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(15), cancellationToken);
                if (!await client.WriteAsync(": ping\n\n"))
                {
                    break;
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception) when (exception is IOException or HttpListenerException or ObjectDisposedException)
        {
            // A disconnected peer is removed and closed in the finally block.
        }
        finally
        {
            if (client is not null && _clients.TryRemove(id, out _))
            {
                await client.DisposeAsync();
            }
            else if (client is null)
            {
                context.Response.Close();
            }
        }
    }

    private static bool IsEventsRequest(HttpListenerRequest request) =>
        string.Equals(request.HttpMethod, "GET", StringComparison.OrdinalIgnoreCase) &&
        string.Equals(request.Url?.AbsolutePath, "/_aibou/events", StringComparison.OrdinalIgnoreCase);

    private (IWebFileResolver Resolver, bool CrossOriginIsolated) GetRoot()
    {
        lock (_resolverLock)
        {
            return (_resolver, _crossOriginIsolated);
        }
    }

    private static (string? Path, string? Encoding) FindPrecompressedFile(string path, string? acceptEncoding)
    {
        double brotliQuality = GetEncodingQuality(acceptEncoding, "br");
        double gzipQuality = GetEncodingQuality(acceptEncoding, "gzip");
        string? brotliPath = brotliQuality > 0 && File.Exists(path + ".br") ? path + ".br" : null;
        string? gzipPath = gzipQuality > 0 && File.Exists(path + ".gz") ? path + ".gz" : null;
        if (brotliPath is not null && (gzipPath is null || brotliQuality >= gzipQuality))
        {
            return (brotliPath, "br");
        }

        return gzipPath is null ? (null, null) : (gzipPath, "gzip");
    }

    private static double GetEncodingQuality(string? acceptEncoding, string encoding)
    {
        if (string.IsNullOrWhiteSpace(acceptEncoding))
        {
            return 0;
        }

        foreach (string value in acceptEncoding.Split(','))
        {
            string[] parts = value.Trim().Split(';', StringSplitOptions.TrimEntries);
            if (!parts[0].Equals(encoding, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (string parameter in parts.Skip(1))
            {
                if (parameter.StartsWith("q=", StringComparison.OrdinalIgnoreCase) &&
                    double.TryParse(parameter.AsSpan(2), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double quality))
                {
                    return Math.Clamp(quality, 0, 1);
                }

                if (parameter.StartsWith("q=", StringComparison.OrdinalIgnoreCase))
                {
                    return 0;
                }
            }

            return 1;
        }

        return 0;
    }

    private static bool IsContentManifest(string relativePath) =>
        relativePath.EndsWith("/manifest.json", StringComparison.OrdinalIgnoreCase) ||
        relativePath.Equals("manifest.json", StringComparison.OrdinalIgnoreCase);

    private static bool IsHashNamedBundle(string relativePath)
    {
        int marker = relativePath.LastIndexOf("/bundles/", StringComparison.OrdinalIgnoreCase);
        if (marker < 0 || !relativePath.EndsWith(".pak", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string fileName = relativePath[(marker + "/bundles/".Length)..^".pak".Length];
        if (fileName.Length != 64)
        {
            return false;
        }

        try
        {
            return Convert.FromHexString(fileName).Length == 32;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private sealed class SseClient(HttpListenerResponse response) : IAsyncDisposable
    {
        private readonly SemaphoreSlim _writeLock = new(1, 1);
        private bool _disposed;

        public async Task<bool> WriteAsync(string text)
        {
            await _writeLock.WaitAsync();
            try
            {
                if (_disposed)
                {
                    return false;
                }

                byte[] bytes = System.Text.Encoding.UTF8.GetBytes(text);
                await response.OutputStream.WriteAsync(bytes);
                await response.OutputStream.FlushAsync();
                return true;
            }
            catch (Exception exception) when (exception is IOException or HttpListenerException or ObjectDisposedException)
            {
                return false;
            }
            finally
            {
                _writeLock.Release();
            }
        }

        public async ValueTask DisposeAsync()
        {
            await _writeLock.WaitAsync();
            try
            {
                if (!_disposed)
                {
                    _disposed = true;
                    response.Close();
                }
            }
            finally
            {
                _writeLock.Release();
                _writeLock.Dispose();
            }
        }
    }
}
