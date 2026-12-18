using System.CommandLine;
using System.Net;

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

            context.Response.ContentType = ToolPaths.GetMimeType(fullPath);
            context.Response.ContentLength64 = new FileInfo(fullPath).Length;
            if (!string.Equals(context.Request.HttpMethod, "HEAD", StringComparison.OrdinalIgnoreCase))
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
}
