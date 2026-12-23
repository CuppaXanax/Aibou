using System.CommandLine;

namespace Aibou.Tool;

internal static class ServeCommand
{
    public static Command Create()
    {
        Command command = new("serve", "Serve a browser build on loopback.");
        Argument<string> directory = new("web-output-directory");
        Option<int> port = ToolOptions.Port();
        Option<bool> crossOriginIsolated = new("--cross-origin-isolated")
        {
            Description = "Add COOP/COEP headers required by threaded WebAssembly."
        };
        command.Arguments.Add(directory);
        command.Options.Add(port);
        command.Options.Add(crossOriginIsolated);
        command.SetAction(async (parseResult, _) =>
            await RunAsync(
                parseResult.GetValue(directory)!,
                parseResult.GetValue(port),
                parseResult.GetValue(crossOriginIsolated)));
        return command;
    }

    internal static async Task<int> RunAsync(string directory, int port, bool crossOriginIsolated = false)
    {
        string root = Path.GetFullPath(directory);
        using CancellationTokenSource cancellation = new();
        ConsoleCancelEventHandler handler = (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cancellation.Cancel();
        };
        Console.CancelKeyPress += handler;
        try
        {
            await using WebServer server = new(
                new DirectoryResolver(root),
                port,
                development: false,
                crossOriginIsolated: crossOriginIsolated);
            string isolation = crossOriginIsolated ? " (COOP/COEP enabled)" : string.Empty;
            Console.WriteLine($"Serving {root} at http://127.0.0.1:{port}/{isolation} (Ctrl+C to stop)");
            await server.RunAsync(cancellation.Token);
        }
        finally
        {
            Console.CancelKeyPress -= handler;
        }

        return 0;
    }
}
