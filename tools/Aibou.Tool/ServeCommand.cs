using System.CommandLine;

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
        using CancellationTokenSource cancellation = new();
        ConsoleCancelEventHandler handler = (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cancellation.Cancel();
        };
        Console.CancelKeyPress += handler;
        try
        {
            await using WebServer server = new(new DirectoryResolver(root), port, development: false);
            Console.WriteLine($"Serving {root} at http://127.0.0.1:{port}/ (Ctrl+C to stop)");
            await server.RunAsync(cancellation.Token);
        }
        finally
        {
            Console.CancelKeyPress -= handler;
        }

        return 0;
    }
}
