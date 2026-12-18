using System.CommandLine;
using System.Net;
using System.Globalization;

namespace Aibou.Tool;

internal static class ServeCommand
{
    public static Command Create()
    {
        Command command = new("serve", "Serve a browser build on loopback.");
        Argument<string> directory = new("web-output-directory");
        Option<int> port = ToolOptions.Port();
        command.Arguments.Add(directory);
        command.Options.Add(port);
        command.SetAction(async (parseResult, _) =>
            await RunAsync(parseResult.GetValue(directory)!, parseResult.GetValue(port)));
        return command;
    }

    internal static async Task<int> RunAsync(string directory, int port)
    {
        string root = Path.GetFullPath(directory);
        if (port is < 1 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(port), "The port must be between 1 and 65535.");
        }
        if (!Directory.Exists(root))
        {
            throw new DirectoryNotFoundException($"Web output directory '{root}' does not exist.");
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
            Console.WriteLine($"Serving {root} at http://127.0.0.1:{port}/ (Ctrl+C to stop)");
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

                inFlight.Add(RespondAsync(context, root));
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
            string requestedPath = context.Request.Url?.AbsolutePath ?? "/";
            string relativePath = requestedPath.TrimStart('/');
            if (string.IsNullOrEmpty(relativePath))
            {
                relativePath = "index.html";
            }
            if (!ToolPaths.TryResolveUnderRoot(root, relativePath, out string fullPath) || !File.Exists(fullPath))
            {
                context.Response.StatusCode = (int)HttpStatusCode.NotFound;
                return;
            }

            string relativeNormalized = relativePath.Replace('\\', '/');
            string servedPath = fullPath;
            string? encoding = null;
            (string? compressedPath, string? contentEncoding) = FindPrecompressedFile(fullPath, context.Request.Headers["Accept-Encoding"]);
            if (compressedPath is not null)
            {
                servedPath = compressedPath;
                encoding = contentEncoding;
            }

            context.Response.ContentType = ToolPaths.GetMimeType(fullPath);
            context.Response.ContentLength64 = new FileInfo(servedPath).Length;
            context.Response.Headers[HttpResponseHeader.Vary] = "Accept-Encoding";
            if (encoding is not null)
            {
                context.Response.Headers[HttpResponseHeader.ContentEncoding] = encoding;
            }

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
}
